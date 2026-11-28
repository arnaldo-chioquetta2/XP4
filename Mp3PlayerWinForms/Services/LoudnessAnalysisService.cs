using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using XP3.Models;

namespace XP3.Services
{
    /// <summary>
    /// Offline BS.1770-style analysis. It deliberately does not use the playback pipeline.
    /// </summary>
    public sealed class LoudnessAnalysisService
    {
        public const int AnalysisVersion = 2;

        private const double LoudnessOffset = -0.691;
        private const double AbsoluteGateLufs = -70.0;
        private const double RelativeGateLufs = -10.0;
        private const double BlockSeconds = 0.4;
        private const double BlockOverlap = 0.75;
        private const int TruePeakOversampling = 4;
        private const int TruePeakFIRTapsPerPhase = 32;

        public LoudnessAnalysisResult Analyze(string filePath, CancellationToken cancellationToken = default(CancellationToken))
        {
            if (string.IsNullOrWhiteSpace(filePath))
                return LoudnessAnalysisResult.Failure("O caminho do arquivo não foi informado.");
            if (!File.Exists(filePath))
                return LoudnessAnalysisResult.Failure("O arquivo não existe.");

            try
            {
                using (var reader = new MediaFoundationReader(filePath))
                {
                    var sampleProvider = reader.ToSampleProvider();
                    int sampleRate = sampleProvider.WaveFormat.SampleRate;
                    int channels = sampleProvider.WaveFormat.Channels;
                    if (sampleRate <= 0 || channels <= 0)
                        return LoudnessAnalysisResult.Failure("O arquivo não possui formato de áudio válido.");
                    if (channels != 1 && channels != 2)
                        return LoudnessAnalysisResult.Failure("A análise LUFS suporta somente áudio mono ou stereo nesta versão.");

                    var filters = CreateKWeightingFilters(sampleRate, channels);
                    var analyzer = new StreamingAnalyzer(sampleRate, channels, filters);
                    var buffer = new float[Math.Max(4096, sampleRate * channels / 4)];
                    while (true)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        int read = sampleProvider.Read(buffer, 0, buffer.Length);
                        if (read <= 0) break;
                        analyzer.Process(buffer, read, cancellationToken);
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    return analyzer.Finish(reader.TotalTime, filePath);
                }
            }
            catch (OperationCanceledException)
            {
                return LoudnessAnalysisResult.CancelledResult();
            }
            catch (Exception ex)
            {
                return LoudnessAnalysisResult.Failure("Não foi possível analisar o arquivo: " + ex.Message);
            }
        }

        private static BiquadFilter[][] CreateKWeightingFilters(int sampleRate, int channels)
        {
            var result = new BiquadFilter[channels][];
            for (int channel = 0; channel < channels; channel++)
            {
                result[channel] = new[]
                {
                    BiquadFilter.CreateHighPass(sampleRate, 38.1358, 0.500327),
                    BiquadFilter.CreateHighShelf(sampleRate, 1681.974, 4.0, 0.707175)
                };
            }
            return result;
        }

        private sealed class StreamingAnalyzer
        {
            private readonly int _sampleRate;
            private readonly int _channels;
            private readonly BiquadFilter[][] _filters;
            private readonly int _blockFrames;
            private readonly int _hopFrames;
            private readonly List<double> _blockEnergies = new List<double>();
            private readonly Queue<double> _rollingSquares = new Queue<double>();
            private readonly double[] _blockSumSquares;
            private readonly TruePeakFIR[] _firTruePeak;
            private readonly CubicTruePeak[] _cubicTruePeak;
            private int _blockFrameCount;
            private long _totalFrames;

            public StreamingAnalyzer(int sampleRate, int channels, BiquadFilter[][] filters)
            {
                _sampleRate = sampleRate;
                _channels = channels;
                _filters = filters;
                _blockFrames = Math.Max(1, (int)Math.Round(sampleRate * BlockSeconds));
                _hopFrames = Math.Max(1, (int)Math.Round(_blockFrames * (1.0 - BlockOverlap)));
                _blockSumSquares = new double[channels];
                _firTruePeak = new TruePeakFIR[channels];
                _cubicTruePeak = new CubicTruePeak[channels];
                for (int channel = 0; channel < channels; channel++)
                {
                    _firTruePeak[channel] = new TruePeakFIR(TruePeakOversampling, TruePeakFIRTapsPerPhase);
                    _cubicTruePeak[channel] = new CubicTruePeak(TruePeakOversampling);
                }
            }

            public void Process(float[] samples, int sampleCount, CancellationToken cancellationToken)
            {
                int frames = sampleCount / _channels;
                for (int frame = 0; frame < frames; frame++)
                {
                    if ((frame & 2047) == 0) cancellationToken.ThrowIfCancellationRequested();
                    double frameEnergy = 0.0;
                    for (int channel = 0; channel < _channels; channel++)
                    {
                        float sample = samples[frame * _channels + channel];
                        _firTruePeak[channel].Process(sample);
                        _cubicTruePeak[channel].Process(sample);
                        double filtered = _filters[channel][1].Process(_filters[channel][0].Process(sample));
                        frameEnergy += filtered * filtered;
                    }

                    frameEnergy /= _channels;
                    _rollingSquares.Enqueue(frameEnergy);
                    _blockSumSquares[0] += frameEnergy;
                    _blockFrameCount++;
                    _totalFrames++;

                    if (_blockFrameCount >= _blockFrames)
                    {
                        AddBlock(_blockSumSquares[0] / _blockFrames);
                        int discard = Math.Min(_hopFrames, _rollingSquares.Count);
                        for (int i = 0; i < discard; i++)
                            _blockSumSquares[0] -= _rollingSquares.Dequeue();
                        _blockFrameCount -= discard;
                        if (_blockFrameCount < 0) _blockFrameCount = 0;
                    }
                }
            }

            private void AddBlock(double energy)
            {
                _blockEnergies.Add(energy);
            }

            private sealed class TruePeakFIR
            {
                private readonly int _phases;
                private readonly int _tapsPerPhase;
                private readonly double[][] _coefficients;
                private readonly double[] _ring;
                private int _writeIndex;
                private int _count;

                public double PeakLinear { get; private set; }

                public TruePeakFIR(int phases, int tapsPerPhase)
                {
                    _phases = phases;
                    _tapsPerPhase = tapsPerPhase;
                    _coefficients = CreateCoefficients(phases, tapsPerPhase);
                    _ring = new double[tapsPerPhase];
                }

                public void Process(double sample)
                {
                    _ring[_writeIndex] = sample;
                    _writeIndex = (_writeIndex + 1) % _tapsPerPhase;
                    if (_count < _tapsPerPhase) _count++;
                    PeakLinear = Math.Max(PeakLinear, Math.Abs(sample));

                    if (_count < _tapsPerPhase) return;
                    for (int phase = 0; phase < _phases; phase++)
                    {
                        double value = 0.0;
                        for (int tap = 0; tap < _tapsPerPhase; tap++)
                            value += _ring[(_writeIndex + tap) % _tapsPerPhase] * _coefficients[phase][tap];
                        PeakLinear = Math.Max(PeakLinear, Math.Abs(value));
                    }
                }

                private static double[][] CreateCoefficients(int phases, int taps)
                {
                    var coefficients = new double[phases][];
                    double cutoff = 0.5;
                    double center = (taps - 1) / 2.0;
                    for (int phase = 0; phase < phases; phase++)
                    {
                        coefficients[phase] = new double[taps];
                        double sum = 0.0;
                        for (int tap = 0; tap < taps; tap++)
                        {
                            double distance = center + phase / (double)phases - tap;
                            double sincArgument = 2.0 * cutoff * distance;
                            double sinc = Math.Abs(sincArgument) < 1e-12
                                ? 1.0
                                : Math.Sin(Math.PI * sincArgument) / (Math.PI * sincArgument);
                            double window = 0.42
                                - 0.5 * Math.Cos(2.0 * Math.PI * tap / (taps - 1))
                                + 0.08 * Math.Cos(4.0 * Math.PI * tap / (taps - 1));
                            coefficients[phase][tap] = 2.0 * cutoff * sinc * window;
                            sum += coefficients[phase][tap];
                        }
                        for (int tap = 0; tap < taps; tap++)
                            coefficients[phase][tap] /= sum;
                    }
                    return coefficients;
                }
            }

            private sealed class CubicTruePeak
            {
                private readonly int _oversampling;
                private readonly float[] _samples = new float[3];
                private long _count;

                public double PeakLinear { get; private set; }

                public CubicTruePeak(int oversampling)
                {
                    _oversampling = oversampling;
                }

                public void Process(float sample)
                {
                    float x0 = _samples[0];
                    float x1 = _samples[1];
                    float x2 = _samples[2];
                    if (_count >= 3)
                    {
                        for (int phase = 1; phase < _oversampling; phase++)
                        {
                            double t = phase / (double)_oversampling;
                            double l0 = -t * (t - 1.0) * (t - 2.0) / 6.0;
                            double l1 = (t + 1.0) * (t - 1.0) * (t - 2.0) / 2.0;
                            double l2 = -(t + 1.0) * t * (t - 2.0) / 2.0;
                            double l3 = (t + 1.0) * t * (t - 1.0) / 6.0;
                            double value = x0 * l0 + x1 * l1 + x2 * l2 + sample * l3;
                            PeakLinear = Math.Max(PeakLinear, Math.Abs(value));
                        }
                    }
                    PeakLinear = Math.Max(PeakLinear, Math.Max(Math.Abs(x2), Math.Abs(sample)));
                    _samples[0] = _samples[1];
                    _samples[1] = _samples[2];
                    _samples[2] = sample;
                    _count++;
                }
            }

            public LoudnessAnalysisResult Finish(TimeSpan duration, string filePath)
            {
                if (_blockFrameCount > 0 && _totalFrames > 0)
                    AddBlock(_blockSumSquares[0] / _blockFrameCount);

                double truePeakLinear = 0.0;
                double cubicPeakLinear = 0.0;
                for (int channel = 0; channel < _channels; channel++)
                {
                    truePeakLinear = Math.Max(truePeakLinear, _firTruePeak[channel].PeakLinear);
                    cubicPeakLinear = Math.Max(cubicPeakLinear, _cubicTruePeak[channel].PeakLinear);
                }

                if (_totalFrames == 0 || _blockEnergies.Count == 0 || !IsFinite(truePeakLinear))
                    return LoudnessAnalysisResult.Failure("O arquivo não contém samples analisáveis.");

                double absoluteEnergy = 0.0;
                int absoluteCount = 0;
                foreach (double energy in _blockEnergies)
                {
                    if (energy <= 0.0) continue;
                    double lufs = LoudnessFromEnergy(energy);
                    if (lufs >= AbsoluteGateLufs)
                    {
                        absoluteEnergy += energy;
                        absoluteCount++;
                    }
                }
                if (absoluteCount == 0)
                    return LoudnessAnalysisResult.Failure("O arquivo contém somente silêncio abaixo do gate absoluto.");

                double relativeGate = LoudnessFromEnergy(absoluteEnergy / absoluteCount) + RelativeGateLufs;
                double gatedEnergy = 0.0;
                int gatedCount = 0;
                foreach (double energy in _blockEnergies)
                {
                    if (energy <= 0.0) continue;
                    double lufs = LoudnessFromEnergy(energy);
                    if (lufs >= AbsoluteGateLufs && lufs >= relativeGate)
                    {
                        gatedEnergy += energy;
                        gatedCount++;
                    }
                }
                if (gatedCount == 0)
                    return LoudnessAnalysisResult.Failure("Nenhum bloco válido após o gating relativo.");

                double loudness = LoudnessFromEnergy(gatedEnergy / gatedCount);
                double truePeakDb = truePeakLinear <= 0.0 ? double.NegativeInfinity : 20.0 * Math.Log10(truePeakLinear);
                double cubicPeakDb = cubicPeakLinear <= 0.0 ? double.NegativeInfinity : 20.0 * Math.Log10(cubicPeakLinear);
                if (!IsFinite(loudness) || !IsFinite(truePeakDb) || !IsFinite(cubicPeakDb))
                    return LoudnessAnalysisResult.Failure("A análise produziu valores numéricos inválidos.");
                return LoudnessAnalysisResult.Successful(loudness, truePeakDb, cubicPeakDb, duration, AnalysisVersion, filePath);
            }

            private static double LoudnessFromEnergy(double energy)
            {
                return LoudnessOffset + 10.0 * Math.Log10(energy);
            }

            private static bool IsFinite(double value)
            {
                return !double.IsNaN(value) && !double.IsInfinity(value);
            }
        }

        private sealed class BiquadFilter
        {
            private readonly double _b0;
            private readonly double _b1;
            private readonly double _b2;
            private readonly double _a1;
            private readonly double _a2;
            private double _x1;
            private double _x2;
            private double _y1;
            private double _y2;

            private BiquadFilter(double b0, double b1, double b2, double a1, double a2)
            {
                _b0 = b0; _b1 = b1; _b2 = b2; _a1 = a1; _a2 = a2;
            }

            public double Process(double input)
            {
                double output = _b0 * input + _b1 * _x1 + _b2 * _x2 - _a1 * _y1 - _a2 * _y2;
                _x2 = _x1; _x1 = input; _y2 = _y1; _y1 = output;
                return output;
            }

            public static BiquadFilter CreateHighPass(int sampleRate, double frequency, double q)
            {
                double w0 = 2.0 * Math.PI * frequency / sampleRate;
                double alpha = Math.Sin(w0) / (2.0 * q);
                double cos = Math.Cos(w0);
                double a0 = 1.0 + alpha;
                return new BiquadFilter((1.0 + cos) / 2.0 / a0, -(1.0 + cos) / a0,
                    (1.0 + cos) / 2.0 / a0, -2.0 * cos / a0, (1.0 - alpha) / a0);
            }

            public static BiquadFilter CreateHighShelf(int sampleRate, double frequency, double gainDb, double slope)
            {
                double a = Math.Pow(10.0, gainDb / 40.0);
                double w0 = 2.0 * Math.PI * frequency / sampleRate;
                double cos = Math.Cos(w0);
                double sin = Math.Sin(w0);
                double alpha = sin / 2.0 * Math.Sqrt((a + 1.0 / a) * (1.0 / slope - 1.0) + 2.0);
                double twoSqrtAAlpha = 2.0 * Math.Sqrt(a) * alpha;
                double b0 = a * ((a + 1.0) + (a - 1.0) * cos + twoSqrtAAlpha);
                double b1 = -2.0 * a * ((a - 1.0) + (a + 1.0) * cos);
                double b2 = a * ((a + 1.0) + (a - 1.0) * cos - twoSqrtAAlpha);
                double a0 = (a + 1.0) - (a - 1.0) * cos + twoSqrtAAlpha;
                double a1 = 2.0 * ((a - 1.0) - (a + 1.0) * cos);
                double a2 = (a + 1.0) - (a - 1.0) * cos - twoSqrtAAlpha;
                return new BiquadFilter(b0 / a0, b1 / a0, b2 / a0, a1 / a0, a2 / a0);
            }
        }
    }
}
