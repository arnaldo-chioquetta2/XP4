using System;
using System.Collections.Generic;

namespace XP3.Models
{
    public enum EstadoRodadaAEscolher { Ativa, Encerrada }

    public class AEscolherEvaluationState
    {
        public int Version { get; set; } = 2;
        public string ActiveRoundId { get; set; }
        public List<AEscolherRound> Rounds { get; set; } = new List<AEscolherRound>();
    }

    public class AEscolherRound
    {
        public string RoundId { get; set; }
        public DateTime StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public EstadoRodadaAEscolher State { get; set; }
        public bool RecommendationSuspendedAfterImport { get; set; }
        public List<AEscolherParticipant> Participants { get; set; } = new List<AEscolherParticipant>();
        public List<AEscolherImport> Importations { get; set; } = new List<AEscolherImport>();
    }

    public class AEscolherImport
    {
        public DateTime ImportedAt { get; set; }
        public string Origin { get; set; }
        public List<string> ParticipantIds { get; set; } = new List<string>();
    }

    public class AEscolherParticipant
    {
        public string ParticipantId { get; set; }
        public int TrackId { get; set; }
        public string PhysicalPath { get; set; }
        public string NormalizedPath { get; set; }
        public string Title { get; set; }
        public string Band { get; set; }
        public bool Evaluated { get; set; }
        public bool Approved { get; set; }
        public bool Listened { get; set; }
        public DateTime AddedAt { get; set; }
        public DateTime? EvaluatedAt { get; set; }
        public DateTime? ApprovedAt { get; set; }
        public DateTime? ListenedAt { get; set; }
        public string LastDecision { get; set; }
        public string AddedFrom { get; set; }
    }
}
