using System;

namespace XP3.Models
{
    public sealed class LoudnessAnalysisResult
    {
        public bool Success { get; private set; }
        public bool IsCancelled { get; private set; }
        public double LoudnessLufs { get; private set; }
        public double TruePeakDb { get; private set; }
        public double TruePeakCubicDb { get; private set; }
        public TimeSpan Duration { get; private set; }
        public int AnalysisVersion { get; private set; }
        public string FilePath { get; private set; }
        public string Error { get; private set; }

        public static LoudnessAnalysisResult Successful(double loudnessLufs, double truePeakDb, double truePeakCubicDb, TimeSpan duration, int version, string filePath)
        {
            return new LoudnessAnalysisResult
            {
                Success = true,
                LoudnessLufs = loudnessLufs,
                TruePeakDb = truePeakDb,
                TruePeakCubicDb = truePeakCubicDb,
                Duration = duration,
                AnalysisVersion = version,
                FilePath = filePath
            };
        }

        public static LoudnessAnalysisResult Failure(string error)
        {
            return new LoudnessAnalysisResult { Error = error ?? "Falha desconhecida na análise." };
        }

        public static LoudnessAnalysisResult CancelledResult()
        {
            return new LoudnessAnalysisResult { IsCancelled = true, Error = "Análise cancelada." };
        }
    }
}
