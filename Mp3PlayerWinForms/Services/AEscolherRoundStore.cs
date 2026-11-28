using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Collections.Generic;
using System.Xml.Serialization;
using XP3.Models;

namespace XP3.Services
{
    public sealed class AEscolherRoundStore
    {
        private const string LogMarker = "[AE-RODADA]";
        private readonly string _filePath;

        public AEscolherRoundStore() : this(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XP3", "AEscolher_Avaliacao_v2.xml")) { }

        public AEscolherRoundStore(string filePath)
        {
            if (string.IsNullOrWhiteSpace(filePath)) throw new ArgumentException("Caminho obrigatório.", nameof(filePath));
            _filePath = Path.GetFullPath(filePath);
        }

        public string FilePath => _filePath;

        public AEscolherEvaluationState LoadState()
        {
            if (!File.Exists(_filePath)) return new AEscolherEvaluationState();
            try
            {
                using (var stream = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var state = new XmlSerializer(typeof(AEscolherEvaluationState)).Deserialize(stream) as AEscolherEvaluationState;
                    Validate(state);
                    Normalize(state);
                    return state;
                }
            }
            catch (Exception ex)
            {
                Log("Falha", "Etapa=Carregar Motivo=" + ex.GetType().Name);
                throw new InvalidDataException("Estado v2 inválido; arquivo preservado.", ex);
            }
        }

        public void SaveState(AEscolherEvaluationState state)
        {
            Validate(state);
            Normalize(state);
            string directory = Path.GetDirectoryName(_filePath);
            Directory.CreateDirectory(directory);
            string temp = _filePath + ".tmp";
            string backup = _filePath + ".bak";
            try
            {
                var serializer = new XmlSerializer(typeof(AEscolherEvaluationState));
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    serializer.Serialize(stream, state);
                    stream.Flush(true);
                }
                using (var verify = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read))
                    Validate(serializer.Deserialize(verify) as AEscolherEvaluationState);

                if (File.Exists(_filePath))
                {
                    if (File.Exists(backup)) File.Delete(backup);
                    File.Replace(temp, _filePath, backup, true);
                }
                else File.Move(temp, _filePath);
                Log("Persistencia", "Resultado=SUCESSO Rodadas=" + state.Rounds.Count);
            }
            catch (Exception ex)
            {
                TryDelete(temp);
                Log("Persistencia", "Resultado=FALHA Motivo=" + ex.GetType().Name);
                Log("Falha", "Etapa=Salvar Motivo=" + ex.GetType().Name);
                throw;
            }
        }

        public AEscolherRound CreateRound(AEscolherEvaluationState state, DateTime? startedAt = null)
        {
            Validate(state);
            var current = GetActiveRound(state);
            if (current != null) EndRound(state, current.RoundId, startedAt);
            var round = new AEscolherRound
            {
                RoundId = Guid.NewGuid().ToString("N"),
                StartedAt = (startedAt ?? DateTime.Now).ToUniversalTime(),
                State = EstadoRodadaAEscolher.Ativa
            };
            state.Rounds.Add(round);
            state.ActiveRoundId = round.RoundId;
            Log("RodadaCriada", "RodadaId=" + round.RoundId + " Inicio=" + round.StartedAt.ToString("o"));
            return round;
        }

        public AEscolherEvaluationState CreateRoundAndSave(AEscolherEvaluationState currentState, IEnumerable<Track> initialParticipants)
        {
            Validate(currentState);
            AEscolherEvaluationState candidate;
            var serializer = new XmlSerializer(typeof(AEscolherEvaluationState));
            using (var stream = new MemoryStream())
            {
                serializer.Serialize(stream, currentState);
                stream.Position = 0;
                candidate = serializer.Deserialize(stream) as AEscolherEvaluationState;
            }
            Normalize(candidate);
            var round = CreateRound(candidate);
            foreach (var track in initialParticipants ?? Enumerable.Empty<Track>())
                AddParticipant(candidate, round.RoundId, track, "INICIAL");
            SaveState(candidate);
            return candidate;
        }

        public bool EndRound(AEscolherEvaluationState state, string roundId, DateTime? endedAt = null)
        {
            var round = FindRound(state, roundId);
            if (round == null || round.State != EstadoRodadaAEscolher.Ativa) return false;
            round.State = EstadoRodadaAEscolher.Encerrada;
            round.EndedAt = (endedAt ?? DateTime.Now).ToUniversalTime();
            if (state.ActiveRoundId == round.RoundId) state.ActiveRoundId = null;
            Log("RodadaEncerrada", "RodadaId=" + round.RoundId + " Total=" + round.Participants.Count
                + " Avaliadas=" + round.Participants.Count(p => p.Evaluated)
                + " Aprovadas=" + round.Participants.Count(p => p.Approved)
                + " Escutadas=" + round.Participants.Count(p => p.Listened));
            return true;
        }

        public AEscolherParticipant AddParticipant(AEscolherEvaluationState state, string roundId, Track track, string origin)
        {
            var round = RequireActive(state, roundId);
            if (track == null) throw new ArgumentNullException(nameof(track));
            string path = track.FilePath ?? string.Empty;
            string normalized = NormalizePath(path);
            var byPath = round.Participants.FirstOrDefault(p => normalized.Length > 0 && p.NormalizedPath == normalized);
            if (byPath != null) return byPath;
            var conflictingId = round.Participants.FirstOrDefault(p => track.Id > 0 && p.TrackId == track.Id);
            if (conflictingId != null)
                Log("ConflitoIdentidade", "RodadaId=" + round.RoundId + " TrackId=" + track.Id + " CaminhoAntigo=" + SafeLog(conflictingId.PhysicalPath) + " CaminhoNovo=" + SafeLog(path));

            string identity = normalized.Length > 0 ? normalized : "UNRESOLVED|" + track.Id + "|" + (track.Title ?? string.Empty) + "|" + Guid.NewGuid().ToString("N");
            var participant = new AEscolherParticipant
            {
                ParticipantId = Sha256(identity), TrackId = track.Id, PhysicalPath = path, NormalizedPath = normalized,
                Title = track.Title ?? string.Empty, Band = track.BandName ?? string.Empty,
                AddedAt = DateTime.UtcNow, AddedFrom = origin ?? string.Empty
            };
            round.Participants.Add(participant);
            Log("ParticipanteAdicionado", "RodadaId=" + round.RoundId + " TrackId=" + track.Id + " ParticipantId=" + participant.ParticipantId + " Origem=" + SafeLog(origin));
            return participant;
        }

        public bool RegisterEvaluation(AEscolherEvaluationState state, string roundId, string participantId, string type)
        {
            var p = FindActiveParticipant(state, roundId, participantId);
            var round = RequireActive(state, roundId);
            if (p.Evaluated)
            {
                if (!round.RecommendationSuspendedAfterImport) return false;
                round.RecommendationSuspendedAfterImport = false;
                return true;
            }
            p.Evaluated = true; p.EvaluatedAt = DateTime.UtcNow; p.LastDecision = type ?? string.Empty;
            round.RecommendationSuspendedAfterImport = false;
            LogDecision(roundId, p, type); return true;
        }

        public bool RegisterApproval(AEscolherEvaluationState state, string roundId, string participantId, string type)
        {
            var p = FindActiveParticipant(state, roundId, participantId);
            var round = RequireActive(state, roundId);
            bool changed = !p.Evaluated || !p.Approved || round.RecommendationSuspendedAfterImport;
            p.Evaluated = true; p.EvaluatedAt = p.EvaluatedAt ?? DateTime.UtcNow;
            p.Approved = true; p.ApprovedAt = p.ApprovedAt ?? DateTime.UtcNow; p.LastDecision = type ?? string.Empty;
            round.RecommendationSuspendedAfterImport = false;
            if (changed) LogDecision(roundId, p, type);
            return changed;
        }

        public bool RegisterListening(AEscolherEvaluationState state, string roundId, string participantId)
        {
            var p = FindActiveParticipant(state, roundId, participantId);
            if (p.Listened) return false;
            p.Listened = true; p.ListenedAt = DateTime.UtcNow;
            Log("Escuta", "RodadaId=" + roundId + " TrackId=" + p.TrackId + " ParticipantId=" + p.ParticipantId);
            return true;
        }

        public bool RegisterRejection(AEscolherEvaluationState state, string roundId, string participantId, string type)
        {
            var p = FindActiveParticipant(state, roundId, participantId);
            var round = RequireActive(state, roundId);
            bool changed = !p.Evaluated || p.Approved || round.RecommendationSuspendedAfterImport;
            p.Evaluated = true;
            p.EvaluatedAt = p.EvaluatedAt ?? DateTime.UtcNow;
            p.Approved = false;
            p.ApprovedAt = null;
            p.LastDecision = type ?? "APAGAR";
            round.RecommendationSuspendedAfterImport = false;
            if (changed) LogDecision(roundId, p, type ?? "APAGAR");
            return changed;
        }

        public int RegisterImportation(AEscolherEvaluationState state, string roundId, System.Collections.Generic.IEnumerable<Track> tracks, string origin)
        {
            var round = RequireActive(state, roundId);
            var ids = new System.Collections.Generic.List<string>();
            var existentes = new System.Collections.Generic.HashSet<string>(round.Participants.Select(p => p.ParticipantId), StringComparer.Ordinal);
            foreach (var track in tracks ?? Enumerable.Empty<Track>())
            {
                var participant = AddParticipant(state, roundId, track, origin ?? "IMPORTACAO");
                if (!existentes.Contains(participant.ParticipantId) && !ids.Contains(participant.ParticipantId)) ids.Add(participant.ParticipantId);
            }
            if (ids.Count == 0) return 0;
            round.Importations.Add(new AEscolherImport
            {
                ImportedAt = DateTime.UtcNow,
                Origin = origin ?? string.Empty,
                ParticipantIds = ids
            });
            round.RecommendationSuspendedAfterImport = true;
            return ids.Count;
        }

        public AEscolherRound GetActiveRound(AEscolherEvaluationState state)
        {
            var round = string.IsNullOrWhiteSpace(state?.ActiveRoundId) ? null : FindRound(state, state.ActiveRoundId);
            return round?.State == EstadoRodadaAEscolher.Ativa ? round : null;
        }

        public AEscolherParticipant FindParticipant(AEscolherEvaluationState state, string roundId, Track track)
        {
            var round = GetActiveRound(state);
            if (round == null || round.RoundId != roundId || track == null) return null;
            string normalized = NormalizePath(track.FilePath ?? string.Empty);
            if (normalized.Length > 0)
            {
                var exact = round.Participants.FirstOrDefault(p => p.NormalizedPath == normalized);
                if (exact != null)
                {
                    if (track.Id > 0 && exact.TrackId > 0 && exact.TrackId != track.Id)
                        Log("IdentidadeIncompativel", "TrackId=" + track.Id + " Motivo=MesmoCaminhoOutroTrackId ParticipantId=" + exact.ParticipantId);
                    return exact;
                }
                if (round.Participants.Any(p => p.TrackId == track.Id && p.TrackId > 0))
                    Log("IdentidadeIncompativel", "TrackId=" + track.Id + " Motivo=TrackIdComCaminhoDivergente Caminho=" + SafeLog(track.FilePath));
                return null;
            }

            var byId = round.Participants.Where(p => p.TrackId == track.Id && track.Id > 0).ToList();
            if (byId.Count == 1 && string.IsNullOrWhiteSpace(byId[0].NormalizedPath)) return byId[0];
            if (byId.Count > 0) Log("IdentidadeIncompativel", "TrackId=" + track.Id + " Motivo=CaminhoAusenteOuAmbiguo");
            return null;
        }

        private static AEscolherParticipant FindActiveParticipant(AEscolherEvaluationState state, string id, string participantId)
        {
            var participant = RequireActive(state, id).Participants.FirstOrDefault(p => p.ParticipantId == participantId);
            return participant ?? throw new InvalidOperationException("Participante não pertence à rodada ativa.");
        }

        private static AEscolherRound RequireActive(AEscolherEvaluationState state, string id)
        {
            var round = FindRound(state, id);
            if (round == null || round.State != EstadoRodadaAEscolher.Ativa || state.ActiveRoundId != round.RoundId)
                throw new InvalidOperationException("Rodada inativa; operação recusada.");
            return round;
        }

        private static AEscolherRound FindRound(AEscolherEvaluationState state, string id) => state?.Rounds?.FirstOrDefault(r => r.RoundId == id);

        private static void Validate(AEscolherEvaluationState state)
        {
            if (state == null || state.Version != 2 || state.Rounds == null) throw new InvalidDataException("Versão/estrutura inválida.");
            if (state.Rounds.Any(r => r == null || string.IsNullOrWhiteSpace(r.RoundId) || r.Participants == null || r.Importations == null)) throw new InvalidDataException("Rodada inválida.");
            if (state.Rounds.GroupBy(r => r.RoundId, StringComparer.Ordinal).Any(g => g.Count() != 1)) throw new InvalidDataException("RodadaId duplicado.");
            var active = state.Rounds.Where(r => r.State == EstadoRodadaAEscolher.Ativa).ToList();
            if (active.Count > 1 || (active.Count == 0 && !string.IsNullOrEmpty(state.ActiveRoundId)) || (active.Count == 1 && state.ActiveRoundId != active[0].RoundId))
                throw new InvalidDataException("Referência de rodada ativa inconsistente.");
            foreach (var round in state.Rounds)
                if (round.Participants.Any(p => p == null || string.IsNullOrWhiteSpace(p.ParticipantId)) || round.Participants.GroupBy(p => p.ParticipantId, StringComparer.Ordinal).Any(g => g.Count() != 1))
                    throw new InvalidDataException("Participante inválido ou duplicado.");
        }

        private static void Normalize(AEscolherEvaluationState state)
        {
            if (state.Rounds == null) state.Rounds = new System.Collections.Generic.List<AEscolherRound>();
            foreach (var round in state.Rounds)
            {
                if (round.Participants == null) round.Participants = new System.Collections.Generic.List<AEscolherParticipant>();
                if (round.Importations == null) round.Importations = new System.Collections.Generic.List<AEscolherImport>();
            }
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return string.Empty;
            try { return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).ToUpperInvariant(); }
            catch { return path.Trim().ToUpperInvariant(); }
        }

        private static string Sha256(string value)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static void LogDecision(string roundId, AEscolherParticipant p, string type) =>
            Log("Decisao", "RodadaId=" + roundId + " TrackId=" + p.TrackId + " ParticipantId=" + p.ParticipantId + " Tipo=" + SafeLog(type));
        private static string SafeLog(string value) => (value ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Replace(" ", "_");
        private static void Log(string evt, string details)
        {
            try { LogService.GravarEventoDiagnostico(LogMarker + " Evento=" + evt + " " + details); } catch { }
        }
        private static void TryDelete(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { } }
    }
}
