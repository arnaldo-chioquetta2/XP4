using System;
using System.Linq;

namespace XP3.Models
{
    public class Track
    {
        public int Id { get; set; }
        public string Title { get; set; }
        public int BandId { get; set; }
        public string BandName { get; set; }
        public int? PaisId { get; set; }
        public string PaisNome { get; set; }
        public string FilePath { get; set; }
        public string VideoPath { get; set; }
        public TimeSpan Duration { get; set; }
        public string DurationFormatted => Duration.ToString(@"mm\:ss");
        public int CutIni { get; set; } = -1;
        public int CutFim { get; set; } = -1;
        public int EqualizacaoPresetId { get; set; }
        public int[] EqualizacaoBandas { get; set; } = EqualizerPreset.CreateFlatBands();
        public bool EqualizacaoAtiva { get; set; } = true;
        public bool PossuiBandasEqualizacao => (EqualizacaoBandas != null && EqualizacaoBandas.Any(v => v != 0)) || EqualizacaoPresetId > 0;
        public bool TemEqualizacao => EqualizacaoAtiva && PossuiBandasEqualizacao;
        public int Vez { get; set; }
        public DateTime? LastPlayedAt { get; set; }
        public DateTime? UltimaConclusaoEm { get; set; }
        public int Pular { get; set; }
        public int Pulado { get; set; }
        public double? MaxVol { get; set; }
        public double? LoudnessLufs { get; set; }
        public double? TruePeakDb { get; set; }
        public int? LoudnessAnalysisVersion { get; set; }
        public DateTime? LoudnessAnalyzedAt { get; set; }
        public double FatorPosicaoLista { get; set; }
        public double FatorExecucoesSemana { get; set; }
        public double FatorOrdenacaoFinal { get; set; }
        public int ExecucoesUltimos7Dias { get; set; }

        public double RandomTieBreaker { get; set; } = 0.0;
    }
}
