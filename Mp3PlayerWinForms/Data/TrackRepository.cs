using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Linq;
using XP3.Models;
using XP3.Services;

namespace XP3.Data
{
    public class HistoricoMusicaTocadaItem
    {
        public DateTime DataHora { get; set; }
        public string DataHoraTexto { get; set; }
        public int? ListaId { get; set; }
        public string ListaNome { get; set; }
    }
    public class HistoricoMusicaIniciadaItem
    {
        public DateTime DataHora { get; set; }
        public string DataHoraTexto { get; set; }
        public int? ListaId { get; set; }
        public string ListaNome { get; set; }
        public string Origem { get; set; }
    }
    public class TrackRepository
    {
        private static bool _youtubeColumnChecked = false;
        private static bool _videoColumnChecked = false;
        private static bool _equalizacaoColumnChecked = false;
        private static bool _equalizacaoAtivaColumnChecked = false;
        private static bool _equalizacaoBandasChecked = false;
        private static bool _filePathCompatibilityColumnChecked = false;
        private static bool _prefetsTableChecked = false;
        private static bool _tocadoEmGColumnChecked = false;
        private static bool _maxVolColumnsChecked = false;
        private static bool _loudnessColumnsChecked = false;
        private static bool _maxVolLegacyValuesChecked = false;
        private static bool _historicoMusicaTocadaChecked = false;
        private static bool _historicoMusicaIniciadaChecked = false;
        private const double MaxVolInvalidLegacyThreshold = 10d;

        public TrackRepository()
        {
            EnsureTocadoEmGColumn();
            EnsureEqualizacaoColumn();
            EnsureEqualizacaoAtivaColumn();
            EnsureEqualizacaoBandasColumns();
            EnsureFilePathCompatibilityColumn();
            EnsureMaxVolColumns();
            EnsureMaxVolLegacyValuesFixed();
            EnsureLoudnessColumns();
            EnsureYoutubeColumn();
            EnsureVideoColumn();
            EnsurePrefetsTable();
            EnsureHistoricoMusicaTocadaTable();
            EnsureHistoricoMusicaIniciadaTable();
        }

        public string GetPlaylistName(int playlistId)
        {
            try
            {
                using (var conn = Database.GetConnection())
                {
                    conn.Open();
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "SELECT Nome FROM Lista WHERE ID = @id";
                        cmd.Parameters.AddWithValue("@id", playlistId);
                        var result = cmd.ExecuteScalar();
                        return result != null ? result.ToString() : "Lista Desconhecida";
                    }
                }
            }
            catch
            {
                return "Erro ao carregar";
            }
        }

        public int GetOrInsertBand(string bandName)
        {
            return GetOrInsertBand(bandName, null);
        }

        public int GetOrInsertBand(string bandName, int? paisId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT ID, Pais FROM Banda WHERE TRIM(Nome) = TRIM(@name) COLLATE NOCASE";
                    cmd.Parameters.AddWithValue("@name", bandName);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            int bandId = reader.GetInt32(0);
                            object paisAtual = reader.IsDBNull(1) ? null : (object)reader.GetInt32(1);

                            if (paisId.HasValue && paisAtual == null)
                            {
                                using (var updateCmd = conn.CreateCommand())
                                {
                                    updateCmd.CommandText = "UPDATE Banda SET Pais = @pais WHERE ID = @id";
                                    updateCmd.Parameters.AddWithValue("@pais", paisId.Value);
                                    updateCmd.Parameters.AddWithValue("@id", bandId);
                                    updateCmd.ExecuteNonQuery();
                                }
                            }

                            return bandId;
                        }
                    }
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO Banda (Nome, Lugar, Pais) VALUES (@name, '', @pais); 
                                        SELECT last_insert_rowid();";
                    cmd.Parameters.AddWithValue("@name", bandName);
                    cmd.Parameters.AddWithValue("@pais", paisId.HasValue ? (object)paisId.Value : DBNull.Value);
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        // --- CORREÃ‡ÃƒO CRÃTICA 1: IMPEDIR CRIAÃ‡ÃƒO DE ID DUPLICADO ---
        public List<Pais> GetAllPaises()
        {
            var paises = new List<Pais>();

            using (var conn = Database.GetConnection())
            {
                conn.Open();

                using (var cmd = new SQLiteCommand("SELECT ID, Nome FROM Pais ORDER BY Nome", conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        paises.Add(new Pais
                        {
                            Id = reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                            Nome = reader.IsDBNull(1) ? string.Empty : reader.GetString(1)
                        });
                    }
                }
            }

            return paises;
        }

        public int GetOrInsertPais(string nomePais)
        {
            string nomeNormalizado = (nomePais ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(nomeNormalizado))
            {
                throw new ArgumentException("nomePais não pode ser vazio.", nameof(nomePais));
            }

            using (var conn = Database.GetConnection())
            {
                conn.Open();

                using (var cmd = new SQLiteCommand("SELECT ID FROM Pais WHERE Nome = @nome", conn))
                {
                    cmd.Parameters.AddWithValue("@nome", nomeNormalizado);
                    var existingId = cmd.ExecuteScalar();
                    if (existingId != null && existingId != DBNull.Value)
                    {
                        return Convert.ToInt32(existingId);
                    }
                }

                using (var cmd = new SQLiteCommand("INSERT INTO Pais (Nome) VALUES (@nome); SELECT last_insert_rowid();", conn))
                {
                    cmd.Parameters.AddWithValue("@nome", nomeNormalizado);
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        public void UpdateBandPais(int bandId, int? paisId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();

                using (var cmd = new SQLiteCommand("UPDATE Banda SET Pais = @pais WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@pais", paisId.HasValue ? (object)paisId.Value : DBNull.Value);
                    cmd.Parameters.AddWithValue("@id", bandId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public int AddTrack(Track track)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();

                // 1. Verifica se esse arquivo JÃ ESTÃ CADASTRADO
                using (var checkCmd = conn.CreateCommand())
                {
                    checkCmd.CommandText = "SELECT ID FROM Musica WHERE Lugar = @lugar OR FilePath = @lugar";
                    checkCmd.Parameters.AddWithValue("@lugar", track.FilePath);
                    var existingId = checkCmd.ExecuteScalar();

                    if (existingId != null)
                    {
                        // Se jÃ¡ existe, NÃƒO cria novo. Retorna o ID existente.
                        Debug.WriteLine($"[REPO] Arquivo já existe no banco (ID {existingId}). Reutilizando.");
                        return Convert.ToInt32(existingId);
                    }
                }

                // 2. Se nÃ£o existe, cria novo
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                        INSERT INTO Musica 
                        (Nome, Lugar, FilePath, Banda, Tempo, Tamanho, BitRate, VezErro, MaxVol, Equalizacao, EqualizacaoAtiva, EqMus0, EqMus1, EqMus2, EqMus3, EqMus4, EqMus5, EqMus6, EqMus7, EqMus8, EqMus9, Album, Unid, Pular, Pulado, NaoAchou, CutIni, CutFim) 
                        VALUES 
                        (@nome, @lugar, @lugar, @banda, @tempo, 0, 0, 0, NULL, 0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0); 
                        SELECT last_insert_rowid();";

                    cmd.Parameters.AddWithValue("@nome", track.Title);
                    cmd.Parameters.AddWithValue("@lugar", track.FilePath);
                    cmd.Parameters.AddWithValue("@banda", track.BandId);
                    cmd.Parameters.AddWithValue("@tempo", track.Duration.ToString());

                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        public bool AddTrackToPlaylist(int playlistId, int trackId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();

                // Verifica vÃ­nculo existente
                string checkSql = "SELECT COUNT(*) FROM LisMus WHERE Lista = @lista AND Musica = @musica";
                using (var checkCmd = new SQLiteCommand(checkSql, conn))
                {
                    checkCmd.Parameters.AddWithValue("@lista", playlistId);
                    checkCmd.Parameters.AddWithValue("@musica", trackId);
                    if (Convert.ToInt32(checkCmd.ExecuteScalar()) > 0) return true;
                }

                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO LisMus (Lista, Musica, JaTocou, PosLista) 
                                        VALUES (@lista, @musica, 0, 0)";
                    cmd.Parameters.AddWithValue("@lista", playlistId);
                    cmd.Parameters.AddWithValue("@musica", trackId);
                    try { return cmd.ExecuteNonQuery() > 0; }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[REPO] Falha ao associar Musica={trackId} Lista={playlistId}: {ex.Message}");
                        return false;
                    }
                }
            }
        }

        // --- CORREÃ‡ÃƒO CRÃTICA 2: LIMPEZA PROFUNDA ---
        public void LimparDuplicatasNoBanco()
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var transaction = conn.BeginTransaction())
                {
                    try
                    {
                        // ETAPA A: Limpar duplicatas na tabela de VÃ­nculos (LisMus)
                        // (Mesma mÃºsica na mesma lista vÃ¡rias vezes)
                        string sqlLink = @"
                            DELETE FROM LisMus 
                            WHERE rowid NOT IN (
                                SELECT MIN(rowid) 
                                FROM LisMus 
                                GROUP BY Lista, Musica
                            )";
                        using (var cmd = new SQLiteCommand(sqlLink, conn, transaction)) { cmd.ExecuteNonQuery(); }

                        // ETAPA B: Limpar duplicatas na tabela de Arquivos (Musica)
                        // (Mesmo arquivo cadastrado com IDs diferentes)
                        // ATENÃ‡ÃƒO: Mantemos o MENOR ID (o mais antigo) e deletamos os novos duplicados
                        string sqlMusica = @"
                            DELETE FROM Musica 
                            WHERE ID NOT IN (
                                SELECT MIN(ID) 
                                FROM Musica 
                                GROUP BY Lugar
                            )";
                        using (var cmd = new SQLiteCommand(sqlMusica, conn, transaction)) { cmd.ExecuteNonQuery(); }

                        // ETAPA C: Limpar VÃ­nculos Ã“rfÃ£os
                        // (Links na playlist que apontavam para os IDs que acabamos de deletar na Etapa B)
                        string sqlOrf = "DELETE FROM LisMus WHERE Musica NOT IN (SELECT ID FROM Musica)";
                        using (var cmd = new SQLiteCommand(sqlOrf, conn, transaction)) { cmd.ExecuteNonQuery(); }

                        transaction.Commit();
                        Debug.WriteLine("[REPO] Limpeza Completa (Links e Arquivos) executada.");
                    }
                    catch
                    {
                        transaction.Rollback();
                    }
                }
            }
        }

        public List<Track> GetTracksByPlaylist(int playlistId, int? trackIdParaRetomada = null)
        {
            var tracks = new List<Track>();
            var progRepo = new ProgrammingRepository();
            var config = progRepo.ObterConfiguracao();
            bool intercalarMenosEMaisTocadas = false;

            try
            {
                using (var conn = Database.GetConnection())
                {
                    conn.Open();

                    // 1. Buscamos o nome da lista para a regra da AESCOLHER
                    string nomeLista = "";
                    using (var cmdName = new SQLiteCommand("SELECT Nome FROM Lista WHERE ID = @id", conn))
                    {
                        cmdName.Parameters.AddWithValue("@id", playlistId);
                        nomeLista = cmdName.ExecuteScalar()?.ToString() ?? "";
                    }

                    bool ehAEscolher = string.Equals(nomeLista?.Trim(), "AESCOLHER", StringComparison.OrdinalIgnoreCase);
                    bool usarOrdenacaoOriginal = (!config.ProgramacaoAtiva && ehAEscolher);
                    intercalarMenosEMaisTocadas = !usarOrdenacaoOriginal;
                    DateTime dataLimite = DateTime.Now.AddMinutes(-config.TempoMudaLista);
                    DateTime limiteRepeticao = DateTime.Now.AddHours(-24);

                    if (ehAEscolher)
                    {
                        using (var countCmd = new SQLiteCommand("SELECT COUNT(*) FROM LisMus WHERE Lista = @listaId", conn))
                        {
                            countCmd.Parameters.AddWithValue("@listaId", playlistId);
                            long quantidadePersistida = Convert.ToInt64(countCmd.ExecuteScalar());
                            Debug.WriteLine($"[AE-PERSIST] Evento=Carregamento ListaId={playlistId} QuantidadePersistida={quantidadePersistida}");
                        }
                    }

                    // 2. ATUALIZAMOS O SELECT: IncluÃ­mos m.CutIni e m.CutFim no final
                    string colunas = "m.ID, m.Nome, m.Lugar, m.Tempo, b.ID as BandId, b.Nome as BandName, p.ID as PaisId, p.Nome as PaisNome, m.CutIni, m.CutFim, m.VideoPath, COALESCE(m.Equalizacao, 0) as Equalizacao, COALESCE(m.EqualizacaoAtiva, 1) as EqualizacaoAtiva, COALESCE(m.EqMus0, 0) as EqMus0, COALESCE(m.EqMus1, 0) as EqMus1, COALESCE(m.EqMus2, 0) as EqMus2, COALESCE(m.EqMus3, 0) as EqMus3, COALESCE(m.EqMus4, 0) as EqMus4, COALESCE(m.EqMus5, 0) as EqMus5, COALESCE(m.EqMus6, 0) as EqMus6, COALESCE(m.EqMus7, 0) as EqMus7, COALESCE(m.vez, 0) as Vez, COALESCE(m.Pular, 0) as Pular, COALESCE(m.Pulado, 0) as Pulado, m.MaxVol, m.TocadoEmG, m.LoudnessLufs, m.TruePeakDb, m.LoudnessAnalysisVersion, m.LoudnessAnalyzedAt, hult.UltimaConclusaoEm AS UltimaConclusaoEm";
                    string sql;

                    if (usarOrdenacaoOriginal)
                    {
                        sql = $@"SELECT {colunas} FROM Musica m 
                        LEFT JOIN Banda b ON m.Banda = b.ID 
                        LEFT JOIN Pais p ON b.Pais = p.ID
                        LEFT JOIN (
                            SELECT Musica, MAX(DataHora) AS UltimaConclusaoEm
                            FROM HistoricoMusicaTocada
                            GROUP BY Musica
                        ) hult ON hult.Musica = m.ID
                        JOIN LisMus lm ON m.ID = lm.Musica 
                        WHERE lm.Lista = @listaId
                        GROUP BY m.ID ORDER BY b.Nome ASC, m.Nome ASC";
                    }
                    else
                    {
                        string excecaoRetomada = trackIdParaRetomada.HasValue ? " OR m.ID = @trackIdRetomada" : string.Empty;
                        string filtroTempo = config.ProgramacaoAtiva && !ehAEscolher
                            ? $"AND ((m.TocadoEmG IS NULL OR m.TocadoEmG <= @dataLimite){excecaoRetomada})"
                            : "";
                        string filtroRepeticao = ehAEscolher
                            ? ""
                            : $"AND ((m.TocadoEmG IS NULL OR m.TocadoEmG <= @limiteRepeticao){excecaoRetomada})";
                        sql = $@"SELECT {colunas} FROM Musica m 
                        LEFT JOIN Banda b ON m.Banda = b.ID 
                        LEFT JOIN Pais p ON b.Pais = p.ID
                        LEFT JOIN (
                            SELECT Musica, MAX(DataHora) AS UltimaConclusaoEm
                            FROM HistoricoMusicaTocada
                            GROUP BY Musica
                        ) hult ON hult.Musica = m.ID
                        JOIN LisMus lm ON m.ID = lm.Musica 
                        WHERE lm.Lista = @listaId {filtroTempo}
                        {filtroRepeticao}
                        GROUP BY m.ID ORDER BY m.vez ASC, m.TocadoEmG ASC";
                    }

                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = sql;
                        cmd.Parameters.AddWithValue("@listaId", playlistId);
                        if (sql.Contains("@dataLimite")) cmd.Parameters.AddWithValue("@dataLimite", dataLimite.ToString("yyyy-MM-dd HH:mm:ss"));
                        cmd.Parameters.AddWithValue("@limiteRepeticao", limiteRepeticao.ToString("yyyy-MM-dd HH:mm:ss"));
                        if (sql.Contains("@trackIdRetomada")) cmd.Parameters.AddWithValue("@trackIdRetomada", trackIdParaRetomada.Value);

                        using (var reader = cmd.ExecuteReader())
                        {
                            int total = 0;
                            int comVez = 0;
                            int maxVez = 0;
                            while (reader.Read())
                            {
                                var t = new Track();
                                t.Id = reader.GetInt32(0);
                                t.Title = reader.IsDBNull(1) ? "Sem Título" : reader.GetString(1);
                                t.FilePath = reader.IsDBNull(2) ? "" : reader.GetString(2);

                                // Tempo
                                string tempoStr = reader.IsDBNull(3) ? "00:00:00" : reader.GetString(3);
                                if (TimeSpan.TryParse(tempoStr, out TimeSpan ts)) t.Duration = ts;

                                // Banda
                                t.BandId = reader.IsDBNull(4) ? 0 : reader.GetInt32(4);
                                t.BandName = reader.IsDBNull(5) ? "Desconhecida" : reader.GetString(5);
                                t.PaisId = reader.IsDBNull(6) ? (int?)null : reader.GetInt32(6);
                                t.PaisNome = reader.IsDBNull(7) ? null : reader.GetString(7);

                                // --- NOVOS CAMPOS: CutIni (Ãndice 6) e CutFim (Ãndice 7) ---
                                // Usamos -1 como fallback caso o banco retorne NULL por algum motivo
                                t.CutIni = reader.IsDBNull(8) ? -1 : Convert.ToInt32(reader["CutIni"]);
                                t.CutFim = reader.IsDBNull(9) ? -1 : Convert.ToInt32(reader["CutFim"]);
                                t.VideoPath = reader.IsDBNull(10) ? null : reader["VideoPath"].ToString();
                                t.EqualizacaoPresetId = reader.IsDBNull(11) ? 0 : Convert.ToInt32(reader["Equalizacao"]);
                                t.EqualizacaoAtiva = reader.IsDBNull(12) || Convert.ToInt32(reader["EqualizacaoAtiva"]) != 0;
                                t.EqualizacaoBandas = LerBandasMusica(reader, 13);
                                t.Vez = Convert.ToInt32(reader["Vez"]);
                                t.Pular = Convert.ToInt32(reader["Pular"]);
                                t.Pulado = Convert.ToInt32(reader["Pulado"]);
                                t.MaxVol = NormalizarMaxVolNullable(LerDoubleNullable(reader, "MaxVol"));
                                t.LastPlayedAt = LerDataHora(reader["TocadoEmG"]);
                                t.LoudnessLufs = LerDoubleNullable(reader, "LoudnessLufs");
                                t.TruePeakDb = LerDoubleNullable(reader, "TruePeakDb");
                                t.LoudnessAnalysisVersion = LerIntNullable(reader, "LoudnessAnalysisVersion");
                                t.LoudnessAnalyzedAt = LerDataHora(reader["LoudnessAnalyzedAt"]);
                                t.UltimaConclusaoEm = LerDataHora(reader["UltimaConclusaoEm"]);
                                if (total < 3)
                                {
                                    Debug.WriteLine($"[DB/MAXVOL] Playlist trackId={t.Id} MaxVol={(t.MaxVol.HasValue ? t.MaxVol.Value.ToString("0.###") : "null")}");
                                }

                                total++;
                                if (t.Vez > 0) comVez++;
                                if (t.Vez > maxVez) maxVez = t.Vez;
                                if (t.Vez > 0 && comVez <= 5)
                                {
                                    Debug.WriteLine($"[VEZ][Playlist] ID={t.Id}; Nome={t.Title}; Vez={t.Vez}");
                                }

                                tracks.Add(t);
                            }

                            Debug.WriteLine($"[VEZ][Playlist] playlistId={playlistId}; total={total}; comVez={comVez}; maxVez={maxVez}");
                            if (ehAEscolher)
                            {
                                Debug.WriteLine($"[AE-PERSIST] Evento=Carregamento ListaId={playlistId} QuantidadeExibida={total}");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[REPO_ERRO] GetTracksByPlaylist: {ex.Message}");
            }

            return intercalarMenosEMaisTocadas ? IntercalarMenosEMaisTocadas(tracks) : tracks;
        }

        public List<Track> GetTracksByBand(int bandId)
        {
            var tracks = new List<Track>();
            var progRepo = new ProgrammingRepository();
            var config = progRepo.ObterConfiguracao();

            try
            {
                using (var conn = Database.GetConnection())
                {
                    conn.Open();
                    DateTime dataLimite = DateTime.Now.AddMinutes(-config.TempoMudaLista);
                    DateTime limiteRepeticao = DateTime.Now.AddHours(-24);

                    string colunas = "m.ID, m.Nome, m.Lugar, m.Tempo, b.ID as BandId, b.Nome as BandName, p.ID as PaisId, p.Nome as PaisNome, m.CutIni, m.CutFim, m.VideoPath, COALESCE(m.Equalizacao, 0) as Equalizacao, COALESCE(m.EqualizacaoAtiva, 1) as EqualizacaoAtiva, COALESCE(m.EqMus0, 0) as EqMus0, COALESCE(m.EqMus1, 0) as EqMus1, COALESCE(m.EqMus2, 0) as EqMus2, COALESCE(m.EqMus3, 0) as EqMus3, COALESCE(m.EqMus4, 0) as EqMus4, COALESCE(m.EqMus5, 0) as EqMus5, COALESCE(m.EqMus6, 0) as EqMus6, COALESCE(m.EqMus7, 0) as EqMus7, COALESCE(m.EqMus8, 0) as EqMus8, COALESCE(m.EqMus9, 0) as EqMus9, COALESCE(m.vez, 0) as Vez, COALESCE(m.Pular, 0) as Pular, COALESCE(m.Pulado, 0) as Pulado, m.MaxVol, m.TocadoEmG, m.LoudnessLufs, m.TruePeakDb, m.LoudnessAnalysisVersion, m.LoudnessAnalyzedAt, hult.UltimaConclusaoEm AS UltimaConclusaoEm";
                    string filtroTempo = config.ProgramacaoAtiva ? "AND (m.TocadoEmG IS NULL OR m.TocadoEmG <= @dataLimite)" : "";
                    string sql = $@"SELECT {colunas} FROM Musica m 
                        LEFT JOIN Banda b ON m.Banda = b.ID 
                        LEFT JOIN Pais p ON b.Pais = p.ID
                        LEFT JOIN (
                            SELECT Musica, MAX(DataHora) AS UltimaConclusaoEm
                            FROM HistoricoMusicaTocada
                            GROUP BY Musica
                        ) hult ON hult.Musica = m.ID
                        WHERE m.Banda = @bandId {filtroTempo}
                        ORDER BY m.vez ASC, m.TocadoEmG ASC";

                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = sql;
                        cmd.Parameters.AddWithValue("@bandId", bandId);
                        if (sql.Contains("@dataLimite")) cmd.Parameters.AddWithValue("@dataLimite", dataLimite.ToString("yyyy-MM-dd HH:mm:ss"));
                        cmd.Parameters.AddWithValue("@limiteRepeticao", limiteRepeticao.ToString("yyyy-MM-dd HH:mm:ss"));

                        using (var reader = cmd.ExecuteReader())
                        {
                            int total = 0;
                            int comVez = 0;
                            int maxVez = 0;
                            while (reader.Read())
                            {
                                var t = new Track();
                                t.Id = reader.GetInt32(0);
                                t.Title = reader.IsDBNull(1) ? "Sem Título" : reader.GetString(1);
                                t.FilePath = reader.IsDBNull(2) ? "" : reader.GetString(2);

                                string tempoStr = reader.IsDBNull(3) ? "00:00:00" : reader.GetString(3);
                                if (TimeSpan.TryParse(tempoStr, out TimeSpan ts)) t.Duration = ts;

                                t.BandId = reader.IsDBNull(4) ? 0 : reader.GetInt32(4);
                                t.BandName = reader.IsDBNull(5) ? "Desconhecida" : reader.GetString(5);
                                t.PaisId = reader.IsDBNull(6) ? (int?)null : reader.GetInt32(6);
                                t.PaisNome = reader.IsDBNull(7) ? null : reader.GetString(7);
                                t.CutIni = reader.IsDBNull(8) ? -1 : Convert.ToInt32(reader["CutIni"]);
                                t.CutFim = reader.IsDBNull(9) ? -1 : Convert.ToInt32(reader["CutFim"]);
                                t.VideoPath = reader.IsDBNull(10) ? null : reader["VideoPath"].ToString();
                                t.EqualizacaoPresetId = reader.IsDBNull(11) ? 0 : Convert.ToInt32(reader["Equalizacao"]);
                                t.EqualizacaoAtiva = reader.IsDBNull(12) || Convert.ToInt32(reader["EqualizacaoAtiva"]) != 0;
                                t.EqualizacaoBandas = LerBandasMusica(reader, 13);
                                t.Vez = Convert.ToInt32(reader["Vez"]);
                                t.Pular = Convert.ToInt32(reader["Pular"]);
                                t.Pulado = Convert.ToInt32(reader["Pulado"]);
                                t.MaxVol = NormalizarMaxVolNullable(LerDoubleNullable(reader, "MaxVol"));
                                t.LastPlayedAt = LerDataHora(reader["TocadoEmG"]);
                                t.LoudnessLufs = LerDoubleNullable(reader, "LoudnessLufs");
                                t.TruePeakDb = LerDoubleNullable(reader, "TruePeakDb");
                                t.LoudnessAnalysisVersion = LerIntNullable(reader, "LoudnessAnalysisVersion");
                                t.LoudnessAnalyzedAt = LerDataHora(reader["LoudnessAnalyzedAt"]);
                                t.UltimaConclusaoEm = LerDataHora(reader["UltimaConclusaoEm"]);
                                if (total < 3)
                                {
                                    Debug.WriteLine($"[DB/MAXVOL/BANDA] trackId={t.Id} banda={t.BandName} MaxVol={(t.MaxVol.HasValue ? t.MaxVol.Value.ToString("0.###") : "null")}");
                                }

                                total++;
                                if (t.Vez > 0) comVez++;
                                if (t.Vez > maxVez) maxVez = t.Vez;
                                if (t.Vez > 0 && comVez <= 5)
                                {
                                    Debug.WriteLine($"[VEZ][Band] ID={t.Id}; Nome={t.Title}; Vez={t.Vez}");
                                }

                                tracks.Add(t);
                            }

                            Debug.WriteLine($"[VEZ][Band] bandId={bandId}; total={total}; comVez={comVez}; maxVez={maxVez}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[REPO_ERRO] GetTracksByBand: {ex.Message}");
            }

            return IntercalarMenosEMaisTocadas(tracks);
        }

        private List<Track> IntercalarMenosEMaisTocadas(List<Track> tracksOrdenadasPorMenosTocadas)
        {
            var resultado = new List<Track>(tracksOrdenadasPorMenosTocadas.Count);
            if (tracksOrdenadasPorMenosTocadas == null || tracksOrdenadasPorMenosTocadas.Count == 0)
            {
                return resultado;
            }

            var idsUsados = new HashSet<int>();

            // Gera valor randômico por faixa para desempate nas ordenações
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                byte[] buf = new byte[4];
                foreach (var t in tracksOrdenadasPorMenosTocadas)
                {
                    rng.GetBytes(buf);
                    uint v = BitConverter.ToUInt32(buf, 0);
                    t.RandomTieBreaker = v / (double)UInt32.MaxValue;
                }
            }

            // Ordena as menos tocadas: por Vez crescente e desempata usando RandomTieBreaker
            var menosTocadas = tracksOrdenadasPorMenosTocadas
                .OrderBy(t => t.Vez)
                .ThenBy(t => t.RandomTieBreaker)
                .ThenBy(t => t.LastPlayedAt ?? DateTime.MinValue)
                .ThenBy(t => t.Id)
                .ToList();

            // Ordena as mais tocadas: por Vez decrescente e desempata usando RandomTieBreaker
            var maisTocadas = tracksOrdenadasPorMenosTocadas
                .OrderByDescending(t => t.Vez)
                .ThenBy(t => t.RandomTieBreaker)
                .ThenByDescending(t => t.LastPlayedAt ?? DateTime.MinValue)
                .ThenByDescending(t => t.Id)
                .ToList();

            int indiceMenosTocada = 0;
            int indiceAlternativa = maisTocadas.Count / 2;
            int etapa = 0;

            while (resultado.Count < tracksOrdenadasPorMenosTocadas.Count)
            {
                if (etapa == 1)
                {
                    Track alternativa = ObterProximaAlternativa(maisTocadas, idsUsados, ref indiceAlternativa);
                    if (alternativa != null)
                    {
                        resultado.Add(alternativa);
                        idsUsados.Add(alternativa.Id);
                    }
                }
                else
                {
                    Track menosTocada = ObterProximaMenosTocada(menosTocadas, idsUsados, ref indiceMenosTocada);
                    if (menosTocada != null)
                    {
                        resultado.Add(menosTocada);
                        idsUsados.Add(menosTocada.Id);
                    }
                }

                etapa = (etapa + 1) % 3;

                if (idsUsados.Count >= tracksOrdenadasPorMenosTocadas.Count)
                {
                    break;
                }
            }

            return resultado;
        }

        private Track ObterProximaMenosTocada(List<Track> menosTocadas, HashSet<int> idsUsados, ref int indice)
        {
            while (indice < menosTocadas.Count)
            {
                Track track = menosTocadas[indice++];
                if (track != null && !idsUsados.Contains(track.Id))
                {
                    return track;
                }
            }

            return null;
        }

        private Track ObterProximaAlternativa(List<Track> maisTocadas, HashSet<int> idsUsados, ref int indice)
        {
            while (indice >= 0)
            {
                Track track = maisTocadas[indice--];
                if (track != null && !idsUsados.Contains(track.Id))
                {
                    return track;
                }
            }

            return null;
        }

        // Dentro do seu arquivo TrackRepository.cs

        public void AtualizarCortesMusica(int musicaId, int cutIni, int cutFim)
        {
            try
            {
                using (var conn = Database.GetConnection())
                {
                    conn.Open();
                    string sql = "UPDATE Musica SET CutIni = @cutIni, CutFim = @cutFim WHERE ID = @id";

                    using (var cmd = new SQLiteCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@cutIni", cutIni);
                        cmd.Parameters.AddWithValue("@cutFim", cutFim);
                        cmd.Parameters.AddWithValue("@id", musicaId);

                        cmd.ExecuteNonQuery();
                        System.Diagnostics.Debug.WriteLine($"[REPO] Cortes atualizados para Música ID {musicaId}: Ini={cutIni}, Fim={cutFim}");
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[REPO_ERRO] Falha ao atualizar cortes: {ex.Message}");
            }
        }

        public double? AtualizarMusicaMaxVolSeNulo(int trackId, double maxVol)
        {
            if (trackId <= 0 || double.IsNaN(maxVol) || double.IsInfinity(maxVol) || maxVol <= 0d || maxVol >= MaxVolInvalidLegacyThreshold)
                return null;
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("UPDATE Musica SET MaxVol = @maxVol WHERE ID = @trackId AND (MaxVol IS NULL OR MaxVol <= 0 OR MaxVol >= @limiteInvalido)", conn))
                {
                    cmd.Parameters.AddWithValue("@maxVol", maxVol); cmd.Parameters.AddWithValue("@trackId", trackId); cmd.Parameters.AddWithValue("@limiteInvalido", MaxVolInvalidLegacyThreshold);
                    Debug.WriteLine($"[DB/MAXVOL FLOW] UPDATE_START trackId={trackId} max={maxVol:0.###}");
                    int rows = cmd.ExecuteNonQuery(); Debug.WriteLine($"[DB/MAXVOL FLOW] UPDATE_ROWS trackId={trackId} rowsAffected={rows}");
                }
                using (var select = new SQLiteCommand("SELECT MaxVol FROM Musica WHERE ID = @trackId", conn))
                {
                    select.Parameters.AddWithValue("@trackId", trackId); object result = select.ExecuteScalar();
                    double? valorDepois = result == null || result == DBNull.Value ? (double?)null : NormalizarMaxVolNullable(Convert.ToDouble(result));
                    Debug.WriteLine($"[DB/MAXVOL FLOW] SELECT_AFTER trackId={trackId} maxVolRaw={(result == null || result == DBNull.Value ? "null" : result.ToString())} maxVolValido={valorDepois.HasValue}");
                    Debug.WriteLine($"[PERSIST/MAXVOL] valorDepois={(valorDepois.HasValue ? valorDepois.Value.ToString("0.###") : "null")}"); return valorDepois;
                }
            }
        }
        public double? ObterMusicaMaxVol(int trackId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT MaxVol FROM Musica WHERE ID = @trackId", conn))
                {
                    cmd.Parameters.AddWithValue("@trackId", trackId);
                    var result = cmd.ExecuteScalar();
                    if (result == null || result == DBNull.Value) return null;
                    if (double.TryParse(result.ToString(), out double maxVol)) return NormalizarMaxVolNullable(maxVol);
                    return null;
                }
            }
        }

        public bool AtualizarLoudnessMusica(int musicaId, double loudnessLufs, double truePeakDb, int analysisVersion, DateTime analyzedAt)
        {
            if (musicaId <= 0 || double.IsNaN(loudnessLufs) || double.IsInfinity(loudnessLufs) ||
                double.IsNaN(truePeakDb) || double.IsInfinity(truePeakDb))
                return false;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand(@"
                    UPDATE Musica
                    SET LoudnessLufs = @lufs,
                        TruePeakDb = @truePeakDb,
                        LoudnessAnalysisVersion = @version,
                        LoudnessAnalyzedAt = @analyzedAt
                    WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@id", musicaId);
                    cmd.Parameters.AddWithValue("@lufs", loudnessLufs);
                    cmd.Parameters.AddWithValue("@truePeakDb", truePeakDb);
                    cmd.Parameters.AddWithValue("@version", analysisVersion);
                    cmd.Parameters.AddWithValue("@analyzedAt", analyzedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        public bool LimparAnaliseLoudnessMusica(int musicaId)
        {
            if (musicaId <= 0)
                return false;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand(@"
                    UPDATE Musica
                    SET LoudnessLufs = NULL,
                        TruePeakDb = NULL,
                        LoudnessAnalysisVersion = NULL,
                        LoudnessAnalyzedAt = NULL
                    WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@id", musicaId);
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        public void RecalcularListaMinMaxVol(int listaId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();

                // Etapa 46: a referencia de normalizacao da lista passou a ser a
                // MEDIANA dos MaxVol validos (nivel tipico). Antes era MIN(MaxVol),
                // o que fazia uma unica faixa quase muda atenuar a lista inteira.
                double? minMaxVol = CalcularReferenciaNormalizacaoLista(conn, listaId);

                using (var updateCmd = new SQLiteCommand("UPDATE Lista SET MinMaxVol = @valor WHERE ID = @listaId", conn))
                {
                    updateCmd.Parameters.AddWithValue("@valor", (object)minMaxVol ?? DBNull.Value);
                    updateCmd.Parameters.AddWithValue("@listaId", listaId);
                    updateCmd.ExecuteNonQuery();
                }
            }
        }

        // Etapa 46: leitura sob demanda da referencia de normalizacao da lista.
        // Nao depende do valor persistido em Lista.MinMaxVol (que pode estar
        // desatualizado ou guardar o valor antigo MIN de versoes anteriores).
        public double? ObterReferenciaNormalizacaoLista(int listaId)
        {
            if (listaId <= 0) return null;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                return CalcularReferenciaNormalizacaoLista(conn, listaId);
            }
        }

        // Etapa 46: referencia de normalizacao = MEDIANA dos MaxVol validos da lista.
        // Representa o nivel tipico da lista e e robusta contra outliers: uma faixa
        // quase muda (ou uma medicao ruim) nao pode mais dominar a referencia.
        private double? CalcularReferenciaNormalizacaoLista(SQLiteConnection conn, int listaId)
        {
            if (conn == null || listaId <= 0) return null;

            var valores = new List<double>();

            using (var cmd = new SQLiteCommand(@"
                SELECT m.MaxVol
                FROM Musica m
                INNER JOIN LisMus lm ON lm.Musica = m.ID
                WHERE lm.Lista = @listaId
                  AND m.MaxVol IS NOT NULL
                  AND m.MaxVol > 0
                  AND m.MaxVol < @limiteInvalido", conn))
            {
                cmd.Parameters.AddWithValue("@listaId", listaId);
                cmd.Parameters.AddWithValue("@limiteInvalido", MaxVolInvalidLegacyThreshold);

                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        if (reader.IsDBNull(0)) continue;

                        double valor = Convert.ToDouble(reader.GetValue(0));
                        if (double.IsNaN(valor) || double.IsInfinity(valor) || valor <= 0d) continue;
                        if (valor >= MaxVolInvalidLegacyThreshold) continue;

                        valores.Add(valor);
                    }
                }
            }

            if (valores.Count == 0) return null;

            valores.Sort();
            int meio = valores.Count / 2;
            double mediana = (valores.Count % 2 == 1)
                ? valores[meio]
                : (valores[meio - 1] + valores[meio]) / 2d;

            return NormalizarMaxVolNullable(mediana);
        }

        public double? ObterListaMinMaxVol(int listaId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT MinMaxVol FROM Lista WHERE ID = @listaId", conn))
                {
                    cmd.Parameters.AddWithValue("@listaId", listaId);
                    var result = cmd.ExecuteScalar();
                    if (result == null || result == DBNull.Value) return null;
                    if (double.TryParse(result.ToString(), out double minMaxVol)) return NormalizarMaxVolNullable(minMaxVol);
                    return null;
                }
            }
        }

        public int GetOrCreatePlaylist(string nomeLista)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT ID FROM Lista WHERE Nome = @nome";
                    cmd.Parameters.AddWithValue("@nome", nomeLista);
                    var result = cmd.ExecuteScalar();
                    if (result != null) return Convert.ToInt32(result);
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO Lista (Nome, AutoDel, SempreRandom, NaoRepetir, MinMaxVol, ProxLista, Usu, MenosTocadasPrimeiro, DesabProg) 
                                        VALUES (@nome, 0, 0, 0, NULL, 0, 0, 0, 0); SELECT last_insert_rowid();";
                    cmd.Parameters.AddWithValue("@nome", nomeLista);
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        public Track GetTrackById(int id)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT m.ID, m.Nome, m.Lugar, m.Banda, m.VideoPath, COALESCE(m.Equalizacao, 0), COALESCE(m.EqualizacaoAtiva, 1), COALESCE(m.EqMus0, 0), COALESCE(m.EqMus1, 0), COALESCE(m.EqMus2, 0), COALESCE(m.EqMus3, 0), COALESCE(m.EqMus4, 0), COALESCE(m.EqMus5, 0), COALESCE(m.EqMus6, 0), COALESCE(m.EqMus7, 0), COALESCE(m.EqMus8, 0), COALESCE(m.EqMus9, 0), COALESCE(m.Vez, 0) as Vez, COALESCE(m.Pular, 0), COALESCE(m.Pulado, 0), m.MaxVol, m.LoudnessLufs, m.TruePeakDb, m.LoudnessAnalysisVersion, m.LoudnessAnalyzedAt, hult.UltimaConclusaoEm AS UltimaConclusaoEm FROM Musica m LEFT JOIN (SELECT Musica, MAX(DataHora) AS UltimaConclusaoEm FROM HistoricoMusicaTocada GROUP BY Musica) hult ON hult.Musica = m.ID WHERE m.ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@id", id);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            return new Track
                            {
                                Id = reader.GetInt32(0),
                                Title = reader.GetString(1),
                                FilePath = reader.GetString(2),
                                BandId = reader.GetInt32(3),
                                VideoPath = reader.IsDBNull(4) ? null : reader.GetString(4),
                                EqualizacaoPresetId = reader.IsDBNull(5) ? 0 : reader.GetInt32(5),
                                EqualizacaoAtiva = reader.IsDBNull(6) || reader.GetInt32(6) != 0,
                                EqualizacaoBandas = LerBandasMusica(reader, 7),
                                Vez = reader.IsDBNull(17) ? 0 : reader.GetInt32(17),
                                Pular = reader.IsDBNull(18) ? 0 : reader.GetInt32(18),
                                Pulado = reader.IsDBNull(19) ? 0 : reader.GetInt32(19),
                                MaxVol = NormalizarMaxVolNullable(LerDoubleNullable(reader, "MaxVol")),
                                LoudnessLufs = LerDoubleNullable(reader, "LoudnessLufs"),
                                TruePeakDb = LerDoubleNullable(reader, "TruePeakDb"),
                                LoudnessAnalysisVersion = LerIntNullable(reader, "LoudnessAnalysisVersion"),
                                LoudnessAnalyzedAt = LerDataHora(reader["LoudnessAnalyzedAt"]),
                                UltimaConclusaoEm = LerDataHora(reader["UltimaConclusaoEm"]),
                            };
                        }
                    }
                }
            }
            return null;
        }

        public bool ExisteVinculoMusicaLista(int trackId, int playlistId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT COUNT(1) FROM LisMus WHERE Musica = @musica AND Lista = @lista", conn))
                {
                    cmd.Parameters.AddWithValue("@musica", trackId);
                    cmd.Parameters.AddWithValue("@lista", playlistId);
                    return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
                }
            }
        }

        public void AtualizarEqualizacaoMusica(int musicaId, int presetId, bool ativa)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("UPDATE Musica SET Equalizacao = @presetId, EqualizacaoAtiva = @ativa WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@presetId", presetId);
                    cmd.Parameters.AddWithValue("@ativa", ativa ? 1 : 0);
                    cmd.Parameters.AddWithValue("@id", musicaId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void AtualizarBandasEqualizacaoMusica(int musicaId, int[] bandas, bool ativa)
        {
            bandas = NormalizarBandas(bandas);

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand(@"UPDATE Musica 
                                                     SET Equalizacao = 0,
                                                         EqualizacaoAtiva = @ativa,
                                                         EqMus0 = @eq0,
                                                         EqMus1 = @eq1,
                                                         EqMus2 = @eq2,
                                                         EqMus3 = @eq3,
                                                         EqMus4 = @eq4,
                                                         EqMus5 = @eq5,
                                                         EqMus6 = @eq6,
                                                         EqMus7 = @eq7,
                                                         EqMus8 = @eq8,
                                                         EqMus9 = @eq9
                                                     WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@ativa", ativa ? 1 : 0);
                    cmd.Parameters.AddWithValue("@eq0", bandas[0]);
                    cmd.Parameters.AddWithValue("@eq1", bandas[1]);
                    cmd.Parameters.AddWithValue("@eq2", bandas[2]);
                    cmd.Parameters.AddWithValue("@eq3", bandas[3]);
                    cmd.Parameters.AddWithValue("@eq4", bandas[4]);
                    cmd.Parameters.AddWithValue("@eq5", bandas[5]);
                    cmd.Parameters.AddWithValue("@eq6", bandas[6]);
                    cmd.Parameters.AddWithValue("@eq7", bandas[7]);
                    cmd.Parameters.AddWithValue("@eq8", bandas[8]);
                    cmd.Parameters.AddWithValue("@eq9", bandas[9]);
                    cmd.Parameters.AddWithValue("@id", musicaId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public List<EqualizerPreset> ListarPresetsEqualizacao()
        {
            var lista = new List<EqualizerPreset>();

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT ID, Nome, eq0, eq1, eq2, eq3, eq4, eq5, eq6, eq7, eq8, eq9, COALESCE(idPerfil, 0)
                               FROM Prefets
                               ORDER BY Nome";

                using (var cmd = new SQLiteCommand(sql, conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        lista.Add(new EqualizerPreset
                        {
                            Id = reader.GetInt32(0),
                            Nome = reader.IsDBNull(1) ? "Preset" : reader.GetString(1),
                            Eq0 = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                            Eq1 = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                            Eq2 = reader.IsDBNull(4) ? 0 : reader.GetInt32(4),
                            Eq3 = reader.IsDBNull(5) ? 0 : reader.GetInt32(5),
                            Eq4 = reader.IsDBNull(6) ? 0 : reader.GetInt32(6),
                            Eq5 = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                            Eq6 = reader.IsDBNull(8) ? 0 : reader.GetInt32(8),
                            Eq7 = reader.IsDBNull(9) ? 0 : reader.GetInt32(9),
                            Eq8 = reader.IsDBNull(10) ? 0 : reader.GetInt32(10),
                            Eq9 = reader.IsDBNull(11) ? 0 : reader.GetInt32(11),
                            IdPerfil = reader.IsDBNull(12) ? 0 : reader.GetInt32(12)
                        });
                    }
                }
            }

            return lista;
        }

        public EqualizerPreset ObterPresetEqualizacao(int presetId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT ID, Nome, eq0, eq1, eq2, eq3, eq4, eq5, eq6, eq7, eq8, eq9, COALESCE(idPerfil, 0)
                               FROM Prefets
                               WHERE ID = @id";

                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@id", presetId);

                    using (var reader = cmd.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            return new EqualizerPreset
                            {
                                Id = reader.GetInt32(0),
                                Nome = reader.IsDBNull(1) ? "Preset" : reader.GetString(1),
                                Eq0 = reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                                Eq1 = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                                Eq2 = reader.IsDBNull(4) ? 0 : reader.GetInt32(4),
                                Eq3 = reader.IsDBNull(5) ? 0 : reader.GetInt32(5),
                                Eq4 = reader.IsDBNull(6) ? 0 : reader.GetInt32(6),
                                Eq5 = reader.IsDBNull(7) ? 0 : reader.GetInt32(7),
                                Eq6 = reader.IsDBNull(8) ? 0 : reader.GetInt32(8),
                                Eq7 = reader.IsDBNull(9) ? 0 : reader.GetInt32(9),
                                Eq8 = reader.IsDBNull(10) ? 0 : reader.GetInt32(10),
                                Eq9 = reader.IsDBNull(11) ? 0 : reader.GetInt32(11),
                                IdPerfil = reader.IsDBNull(12) ? 0 : reader.GetInt32(12)
                            };
                        }
                    }
                }
            }

            return null;
        }

        public int InserirPresetEqualizacao(string nome, int[] bandas, int idPerfil)
        {
            if (bandas == null || bandas.Length != EqualizerPreset.BandCount)
            {
                throw new ArgumentException("O preset precisa ter 10 bandas.", nameof(bandas));
            }

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"INSERT INTO Prefets
                               (Nome, eq0, eq1, eq2, eq3, eq4, eq5, eq6, eq7, eq8, eq9, idPerfil)
                               VALUES
                               (@nome, @eq0, @eq1, @eq2, @eq3, @eq4, @eq5, @eq6, @eq7, @eq8, @eq9, @idPerfil);
                               SELECT last_insert_rowid();";

                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@nome", nome);
                    cmd.Parameters.AddWithValue("@eq0", bandas[0]);
                    cmd.Parameters.AddWithValue("@eq1", bandas[1]);
                    cmd.Parameters.AddWithValue("@eq2", bandas[2]);
                    cmd.Parameters.AddWithValue("@eq3", bandas[3]);
                    cmd.Parameters.AddWithValue("@eq4", bandas[4]);
                    cmd.Parameters.AddWithValue("@eq5", bandas[5]);
                    cmd.Parameters.AddWithValue("@eq6", bandas[6]);
                    cmd.Parameters.AddWithValue("@eq7", bandas[7]);
                    cmd.Parameters.AddWithValue("@eq8", bandas[8]);
                    cmd.Parameters.AddWithValue("@eq9", bandas[9]);
                    cmd.Parameters.AddWithValue("@idPerfil", idPerfil);
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }

        public void DeletarPresetEqualizacao(int presetId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var trans = conn.BeginTransaction())
                {
                    using (var cmdReset = new SQLiteCommand("UPDATE Musica SET Equalizacao = 0 WHERE Equalizacao = @id", conn, trans))
                    {
                        cmdReset.Parameters.AddWithValue("@id", presetId);
                        cmdReset.ExecuteNonQuery();
                    }

                    using (var cmdDelete = new SQLiteCommand("DELETE FROM Prefets WHERE ID = @id", conn, trans))
                    {
                        cmdDelete.Parameters.AddWithValue("@id", presetId);
                        cmdDelete.ExecuteNonQuery();
                    }

                    trans.Commit();
                }
            }
        }

        public void EnsureHistoricoMusicaTocadaTable()
        {
            if (_historicoMusicaTocadaChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var createTable = new SQLiteCommand(@"CREATE TABLE IF NOT EXISTS HistoricoMusicaTocada (
    ID INTEGER PRIMARY KEY AUTOINCREMENT,
    Musica INTEGER NOT NULL,
    DataHora TEXT NOT NULL
);", conn))
                {
                    createTable.ExecuteNonQuery();
                }

                if (!ColumnExists(conn, "HistoricoMusicaTocada", "Lista"))
                {
                    using (var alterCmd = new SQLiteCommand("ALTER TABLE HistoricoMusicaTocada ADD COLUMN Lista INTEGER NULL", conn))
                    {
                        alterCmd.ExecuteNonQuery();
                    }
                }

                using (var createIndex = new SQLiteCommand(@"CREATE INDEX IF NOT EXISTS IX_HistoricoMusicaTocada_Musica_DataHora
ON HistoricoMusicaTocada (Musica, DataHora);", conn))
                {
                    createIndex.ExecuteNonQuery();
                }

                using (var createIndex = new SQLiteCommand(@"CREATE INDEX IF NOT EXISTS IX_HistoricoMusicaTocada_Musica_DataHora_Lista
ON HistoricoMusicaTocada (Musica, DataHora, Lista);", conn))
                {
                    createIndex.ExecuteNonQuery();
                }
            }

            _historicoMusicaTocadaChecked = true;
        }

        public void EnsureHistoricoMusicaIniciadaTable()
        {
            if (_historicoMusicaIniciadaChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var transaction = conn.BeginTransaction())
                {
                    using (var createTable = new SQLiteCommand(@"CREATE TABLE IF NOT EXISTS HistoricoMusicaIniciada (
    ID INTEGER PRIMARY KEY AUTOINCREMENT,
    Musica INTEGER NOT NULL,
    DataHora TEXT NOT NULL,
    Lista INTEGER NULL,
    Origem TEXT NOT NULL
);", conn, transaction))
                    {
                        createTable.ExecuteNonQuery();
                    }

                    using (var createIndex = new SQLiteCommand(@"CREATE INDEX IF NOT EXISTS IX_HistoricoMusicaIniciada_Musica_DataHora
ON HistoricoMusicaIniciada (Musica, DataHora);", conn, transaction))
                    {
                        createIndex.ExecuteNonQuery();
                    }

                    using (var createIndex = new SQLiteCommand(@"CREATE INDEX IF NOT EXISTS IX_HistoricoMusicaIniciada_Musica_DataHora_Lista
ON HistoricoMusicaIniciada (Musica, DataHora, Lista);", conn, transaction))
                    {
                        createIndex.ExecuteNonQuery();
                    }

                    using (var migrateLegacy = new SQLiteCommand(@"INSERT INTO HistoricoMusicaIniciada (Musica, DataHora, Lista, Origem)
SELECT m.ID, TRIM(m.TocadoEmG), NULL, 'LEGACY_TOCADOEMG'
FROM Musica m
WHERE m.TocadoEmG IS NOT NULL
  AND TRIM(m.TocadoEmG) <> ''
  AND datetime(TRIM(m.TocadoEmG)) IS NOT NULL
  AND NOT EXISTS (
      SELECT 1
      FROM HistoricoMusicaIniciada h
      WHERE h.Musica = m.ID
        AND h.DataHora = TRIM(m.TocadoEmG)
        AND h.Origem = 'LEGACY_TOCADOEMG'
  );", conn, transaction))
                    {
                        int migradas = migrateLegacy.ExecuteNonQuery();
                        Debug.WriteLine($"[DB/HIST-INICIO] migracaoLegacy linhas={migradas}");
                    }

                    transaction.Commit();
                }
            }

            _historicoMusicaIniciadaChecked = true;
        }

        public void RegistrarHistoricoMusicaTocada(int trackId, DateTime dataHora)
        {
            RegistrarHistoricoMusicaTocada(trackId, dataHora, null);
        }

        public void RegistrarHistoricoMusicaTocada(int trackId, DateTime dataHora, int? listaId)
        {
            if (trackId <= 0) return;

            try
            {
                using (var conn = Database.GetConnection())
                {
                    conn.Open();
                    Debug.WriteLine($"[DB/HIST] db={AppConfig.DatabasePath} trackId={trackId} listaId={(listaId.HasValue ? listaId.Value.ToString() : "NULL")} dataHora={dataHora:yyyy-MM-dd HH:mm:ss}");
                    using (var cmd = new SQLiteCommand(@"INSERT INTO HistoricoMusicaTocada (Musica, DataHora, Lista)
VALUES (@musica, @dataHora, @lista);", conn))
                    {
                        cmd.Parameters.AddWithValue("@musica", trackId);
                        cmd.Parameters.AddWithValue("@dataHora", dataHora.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                        cmd.Parameters.AddWithValue("@lista", listaId.HasValue ? (object)listaId.Value : DBNull.Value);
                        int linhas = cmd.ExecuteNonQuery();
                        long ultimoId = conn.LastInsertRowId;
                        Debug.WriteLine($"[DB/HIST] insertOk linhas={linhas} lastId={ultimoId}");
                    }
                }

                Debug.WriteLine($"[HISTORICO] Inserido Musica={trackId} Lista={(listaId.HasValue ? listaId.Value.ToString() : "NULL")} DataHora={dataHora:yyyy-MM-dd HH:mm:ss}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[DB/HIST] ERRO trackId={trackId} listaId={(listaId.HasValue ? listaId.Value.ToString() : "NULL")} ex={ex}");
                throw;
            }
        }

        public List<HistoricoMusicaTocadaItem> ObterHistoricoMusicaTocada(int trackId, int limite = 10)
        {
            var historico = new List<HistoricoMusicaTocadaItem>();
            if (trackId <= 0) return historico;
            limite = Math.Max(1, Math.Min(10, limite));

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand(@"SELECT h.DataHora, h.Lista, l.Nome AS ListaNome
FROM HistoricoMusicaTocada h
LEFT JOIN Lista l ON l.ID = h.Lista
WHERE h.Musica = @musica
ORDER BY h.DataHora DESC, h.ID DESC
LIMIT @limite;", conn))
                {
                    cmd.Parameters.AddWithValue("@musica", trackId);
                    cmd.Parameters.AddWithValue("@limite", limite);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            string dataHoraTexto = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
                            DateTime dataHora;
                            bool dataValida = DateTime.TryParseExact(dataHoraTexto, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dataHora);
                            historico.Add(new HistoricoMusicaTocadaItem
                            {
                                DataHora = dataValida ? dataHora : DateTime.MinValue,
                                DataHoraTexto = dataHoraTexto,
                                ListaId = reader.IsDBNull(1) ? (int?)null : reader.GetInt32(1),
                                ListaNome = reader.IsDBNull(2) ? null : reader.GetString(2)
                            });
                        }
                    }
                }
            }

            Debug.WriteLine($"[HISTORICO] Consulta Musica={trackId} Limite={limite} Retornou={historico.Count}");
            return historico;
        }

        public List<HistoricoMusicaIniciadaItem> ObterHistoricoMusicaIniciada(int trackId, int limite = 10)
        {
            var historico = new List<HistoricoMusicaIniciadaItem>();
            if (trackId <= 0) return historico;
            limite = Math.Max(1, Math.Min(10, limite));

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand(@"SELECT h.DataHora, h.Lista, l.Nome AS ListaNome, h.Origem
FROM HistoricoMusicaIniciada h
LEFT JOIN Lista l ON l.ID = h.Lista
WHERE h.Musica = @musica
ORDER BY h.DataHora DESC, h.ID DESC
LIMIT @limite;", conn))
                {
                    cmd.Parameters.AddWithValue("@musica", trackId);
                    cmd.Parameters.AddWithValue("@limite", limite);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            string dataHoraTexto = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
                            DateTime dataHora;
                            bool dataValida = DateTime.TryParseExact(dataHoraTexto, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out dataHora);
                            historico.Add(new HistoricoMusicaIniciadaItem
                            {
                                DataHora = dataValida ? dataHora : DateTime.MinValue,
                                DataHoraTexto = dataHoraTexto,
                                ListaId = reader.IsDBNull(1) ? (int?)null : reader.GetInt32(1),
                                ListaNome = reader.IsDBNull(2) ? null : reader.GetString(2),
                                Origem = reader.IsDBNull(3) ? string.Empty : reader.GetString(3)
                            });
                        }
                    }
                }
            }

            return historico;
        }

        public Dictionary<int, int> ObterContagemReproducoesIniciadasUltimos7Dias(IEnumerable<int> trackIds)
        {
            return ObterContagemReproducoesIniciadasUltimos7Dias(trackIds, DateTime.Now);
        }

        public Dictionary<int, int> ObterContagemReproducoesIniciadasUltimos7Dias(IEnumerable<int> trackIds, DateTime agoraLocal)
        {
            return ObterContagemHistoricoUltimos7Dias(trackIds, agoraLocal, "HistoricoMusicaIniciada");
        }
        public Dictionary<int, int> ObterContagemExecucoesUltimos7Dias(IEnumerable<int> trackIds)
        {
            return ObterContagemExecucoesUltimos7Dias(trackIds, DateTime.Now);
        }

        public Dictionary<int, int> ObterContagemExecucoesUltimos7Dias(IEnumerable<int> trackIds, DateTime agoraLocal)
        {
            return ObterContagemHistoricoUltimos7Dias(trackIds, agoraLocal, "HistoricoMusicaTocada");
        }

        private Dictionary<int, int> ObterContagemHistoricoUltimos7Dias(IEnumerable<int> trackIds, DateTime agoraLocal, string tabelaHistorico)
        {
            var resultado = new Dictionary<int, int>();
            if (trackIds == null) return resultado;
            if (agoraLocal == DateTime.MinValue || agoraLocal == DateTime.MaxValue)
                agoraLocal = DateTime.Now;

            var ids = trackIds.Where(id => id > 0).Distinct().ToList();
            if (ids.Count == 0) return resultado;

            string dataInicio = agoraLocal.AddDays(-7).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            string dataFim = agoraLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            Debug.WriteLine($"[HIST/FAT] intervalo inicio={dataInicio} fim={dataFim} trackIds={ids.Count}");
            const int tamanhoLote = 900;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                for (int inicio = 0; inicio < ids.Count; inicio += tamanhoLote)
                {
                    int quantidade = Math.Min(tamanhoLote, ids.Count - inicio);
                    var parametros = new List<string>(quantidade);
                    using (var cmd = conn.CreateCommand())
                    {
                        for (int i = 0; i < quantidade; i++)
                        {
                            string nomeParametro = "@id" + i;
                            parametros.Add(nomeParametro);
                            cmd.Parameters.AddWithValue(nomeParametro, ids[inicio + i]);
                        }

                        cmd.CommandText = @"SELECT Musica, COUNT(*) AS Total
FROM " + tabelaHistorico + @"
WHERE Musica IN (" + string.Join(",", parametros) + @")
  AND DataHora >= @dataInicio
  AND DataHora <= @dataFim
GROUP BY Musica;";
                        cmd.Parameters.AddWithValue("@dataInicio", dataInicio);
                        cmd.Parameters.AddWithValue("@dataFim", dataFim);

                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                int trackId = Convert.ToInt32(reader["Musica"]);
                                int total = Convert.ToInt32(reader["Total"]);
                                resultado[trackId] = total;
                            }
                        }
                    }
                }
            }

            return resultado;
        }

        public void Tocou(int id)
        {
            AtualizarUltimaReproducao(id, DateTime.Now);
        }

        public int TocouRetornandoVez(int trackId)
        {
            return TocouRetornandoVez(trackId, DateTime.Now);
        }

        public int TocouRetornandoVez(int trackId, DateTime playedAt)
        {
            return TocouRetornandoVez(trackId, playedAt, null);
        }

        public int TocouRetornandoVez(int trackId, DateTime playedAt, int? listaId)
        {
            return AtualizarUltimaReproducaoRetornandoVez(trackId, playedAt, listaId);
        }

        public void AtualizarUltimaReproducao(int trackId, DateTime playedAt)
        {
            AtualizarUltimaReproducaoRetornandoVez(trackId, playedAt);
        }

        private int AtualizarUltimaReproducaoRetornandoVez(int trackId, DateTime playedAt)
        {
            return AtualizarUltimaReproducaoRetornandoVez(trackId, playedAt, null);
        }

        private int AtualizarUltimaReproducaoRetornandoVez(int trackId, DateTime playedAt, int? listaId)
        {
            Debug.WriteLine($"[DB/TOCOU] db={AppConfig.DatabasePath} trackId={trackId} agora={playedAt:yyyy-MM-dd HH:mm:ss}");
            using (var connection = Database.GetConnection())
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                int vezAntes = 0;
                using (var antes = new SQLiteCommand("SELECT COALESCE(Vez, 0) FROM Musica WHERE ID = @ID", connection, transaction))
                {
                    antes.Parameters.AddWithValue("@ID", trackId);
                    object valor = antes.ExecuteScalar();
                    if (valor != null && valor != DBNull.Value) vezAntes = Convert.ToInt32(valor);
                }

                string sql = "Update Musica Set vez = COALESCE(vez, 0) + 1, TocadoEmG = @TocadoEmG where ID = @ID";
                using (var command = new SQLiteCommand(sql, connection, transaction))
                {
                    command.Parameters.AddWithValue("@ID", trackId);
                    command.Parameters.AddWithValue("@TocadoEmG", playedAt.ToString("yyyy-MM-dd HH:mm:ss"));
                    int linhas = command.ExecuteNonQuery();
                    using (var inicio = new SQLiteCommand(@"INSERT INTO HistoricoMusicaIniciada (Musica, DataHora, Lista, Origem)
VALUES (@musica, @dataHora, @lista, 'RUNTIME');", connection, transaction))
                    {
                        inicio.Parameters.AddWithValue("@musica", trackId);
                        inicio.Parameters.AddWithValue("@dataHora", playedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                        inicio.Parameters.AddWithValue("@lista", listaId.HasValue ? (object)listaId.Value : DBNull.Value);
                        inicio.ExecuteNonQuery();
                    }

                    using (var depois = new SQLiteCommand("SELECT COALESCE(Vez, 0) FROM Musica WHERE ID = @ID", connection, transaction))
                    {
                        depois.Parameters.AddWithValue("@ID", trackId);
                        object valor = depois.ExecuteScalar();
                        int vezDepois = valor == null || valor == DBNull.Value ? 0 : Convert.ToInt32(valor);
                        Debug.WriteLine($"[DB/TOCOU] linhasAfetadas={linhas} trackId={trackId}");
                        Debug.WriteLine($"[DB/TOCOU] select vez={vezDepois} ultima={playedAt:yyyy-MM-dd HH:mm:ss}");
                        if (linhas == 0)
                            throw new InvalidOperationException($"Nenhuma linha atualizada para trackId={trackId}");
                        transaction.Commit();
                        return vezDepois;
                    }
                }
                }
            }

        }

        public void ResetarBancoDeDados()
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var transaction = conn.BeginTransaction())
                {
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = "DELETE FROM LisMus; DELETE FROM Musica; DELETE FROM Banda;";
                        cmd.ExecuteNonQuery();
                    }
                    transaction.Commit();
                }
            }
        }

        #region Apagar

        public void AdicionarParaApagarDepois(string caminho, string banda)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();
                string sql = "INSERT INTO ApagarMusicas (Lugar, Banda) VALUES (@Lugar, @Banda)";
                using (var command = new SQLiteCommand(sql, connection))
                {
                    command.Parameters.AddWithValue("@Lugar", caminho);
                    command.Parameters.AddWithValue("@Banda", banda);
                    command.ExecuteNonQuery();
                }
            }
        }

        public void RemoverMusicaDefinitivamente(int trackId)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();
                int bandaId = -1;

                // 1. Busca Banda ID
                using (var cmdBusca = new SQLiteCommand("SELECT Banda FROM Musica WHERE ID = @Id", connection))
                {
                    cmdBusca.Parameters.AddWithValue("@Id", trackId);
                    var result = cmdBusca.ExecuteScalar();
                    if (result != null && result != DBNull.Value) bandaId = Convert.ToInt32(result);
                }

                using (var transaction = connection.BeginTransaction())
                {
                    try
                    {
                        // 2. Remove Links
                        using (var cmd1 = connection.CreateCommand())
                        {
                            cmd1.Transaction = transaction;
                            cmd1.CommandText = "DELETE FROM LisMus WHERE Musica = @Id";
                            cmd1.Parameters.AddWithValue("@Id", trackId);
                            cmd1.ExecuteNonQuery();
                        }

                        // 3. Remove Musica
                        using (var cmd2 = connection.CreateCommand())
                        {
                            cmd2.Transaction = transaction;
                            cmd2.CommandText = "DELETE FROM Musica WHERE ID = @Id";
                            cmd2.Parameters.AddWithValue("@Id", trackId);
                            cmd2.ExecuteNonQuery();
                        }

                        // 4. Limpeza de Banda e Pasta Vazia
                        if (bandaId != -1)
                        {
                            using (var cmdCheck = new SQLiteCommand("SELECT COUNT(*) FROM Musica WHERE Banda = @BandaId", connection, transaction))
                            {
                                cmdCheck.Parameters.AddWithValue("@BandaId", bandaId);
                                long restante = (long)cmdCheck.ExecuteScalar();

                                if (restante == 0)
                                {
                                    string caminhoPastaBanda = string.Empty;
                                    using (var cmdPath = new SQLiteCommand("SELECT Lugar FROM Banda WHERE ID = @BandaId", connection, transaction))
                                    {
                                        cmdPath.Parameters.AddWithValue("@BandaId", bandaId);
                                        caminhoPastaBanda = cmdPath.ExecuteScalar()?.ToString();
                                    }

                                    using (var cmdDelBanda = new SQLiteCommand("DELETE FROM Banda WHERE ID = @BandaId", connection, transaction))
                                    {
                                        cmdDelBanda.Parameters.AddWithValue("@BandaId", bandaId);
                                        cmdDelBanda.ExecuteNonQuery();
                                    }

                                    transaction.Commit();
                                    TentarApagarPastaBanda(caminhoPastaBanda);
                                    return;
                                }
                            }
                        }

                        transaction.Commit();
                    }
                    catch
                    {
                        transaction.Rollback();
                        throw;
                    }
                }
            }
        }

        private void TentarApagarPastaBanda(string caminho)
        {
            if (string.IsNullOrWhiteSpace(caminho) || !Directory.Exists(caminho)) return;
            try
            {
                if (Directory.GetFileSystemEntries(caminho).Length == 0) Directory.Delete(caminho);
            }
            catch { }
        }
        #endregion

        #region Copiar/Mover
        public List<Playlist> GetAllPlaylists()
        {
            var list = new List<Playlist>();
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT ID, Nome, MinMaxVol FROM Lista ORDER BY Nome", conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        list.Add(new Playlist
                        {
                            Id = reader.GetInt32(0),
                            Name = reader.GetString(1),
                            MinMaxVol = NormalizarMaxVolNullable(LerDoubleNullable(reader, "MinMaxVol"))
                        });
                    }
                }
            }
            return list;
        }

        public bool PlaylistNameExists(string nomePlaylist, int? ignorePlaylistId = null)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = "SELECT COUNT(*) FROM Lista WHERE Nome = @nome";
                if (ignorePlaylistId.HasValue)
                {
                    sql += " AND ID <> @id";
                }

                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@nome", nomePlaylist);
                    if (ignorePlaylistId.HasValue)
                    {
                        cmd.Parameters.AddWithValue("@id", ignorePlaylistId.Value);
                    }

                    return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
                }
            }
        }

        public bool RenamePlaylist(int playlistId, string novoNome)
        {
            novoNome = (novoNome ?? string.Empty).Trim();
            if (playlistId <= 0 || string.IsNullOrWhiteSpace(novoNome))
            {
                return false;
            }

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("UPDATE Lista SET Nome = @nome WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@nome", novoNome);
                    cmd.Parameters.AddWithValue("@id", playlistId);
                    return cmd.ExecuteNonQuery() == 1;
                }
            }
        }

        public List<Track> GetAllTracksForPlaylistEditor()
        {
            var tracks = new List<Track>();
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT m.ID, m.Nome, m.Lugar, b.ID as BandId, b.Nome as BandName
                               FROM Musica m
                               LEFT JOIN Banda b ON m.Banda = b.ID
                               ORDER BY b.Nome ASC, m.Nome ASC";

                using (var cmd = new SQLiteCommand(sql, conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        tracks.Add(new Track
                        {
                            Id = reader.GetInt32(0),
                            Title = reader.IsDBNull(1) ? "Sem Título" : reader.GetString(1),
                            FilePath = reader.IsDBNull(2) ? "" : reader.GetString(2),
                            BandId = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                            BandName = reader.IsDBNull(4) ? "Desconhecida" : reader.GetString(4)
                        });
                    }
                }
            }

            return tracks;
        }

        public List<Track> GetTracksByPaisId(int paisId)
        {
            var tracks = new List<Track>();
            const string sql = @"SELECT DISTINCT
                    m.ID, m.Nome, m.Lugar, m.Tempo,
                    b.ID AS BandId, b.Nome AS BandName, b.Pais AS PaisId, p.Nome AS PaisNome,
                    m.CutIni, m.CutFim, m.VideoPath,
                    COALESCE(m.Equalizacao, 0), COALESCE(m.EqualizacaoAtiva, 1),
                    COALESCE(m.EqMus0, 0), COALESCE(m.EqMus1, 0), COALESCE(m.EqMus2, 0),
                    COALESCE(m.EqMus3, 0), COALESCE(m.EqMus4, 0), COALESCE(m.EqMus5, 0),
                    COALESCE(m.EqMus6, 0), COALESCE(m.EqMus7, 0), COALESCE(m.EqMus8, 0),
                    COALESCE(m.EqMus9, 0), COALESCE(m.Vez, 0), COALESCE(m.Pular, 0),
                    COALESCE(m.Pulado, 0), m.MaxVol, m.TocadoEmG, m.LoudnessLufs,
                    m.TruePeakDb, m.LoudnessAnalysisVersion, m.LoudnessAnalyzedAt
                FROM Musica m
                INNER JOIN Banda b ON m.Banda = b.ID
                LEFT JOIN Pais p ON b.Pais = p.ID
                WHERE b.Pais = @paisId
                ORDER BY b.Nome COLLATE NOCASE, m.Nome COLLATE NOCASE";

            try
            {
                using (var conn = Database.GetConnection())
                {
                    conn.Open();
                    using (var cmd = new SQLiteCommand(sql, conn))
                    {
                        cmd.Parameters.AddWithValue("@paisId", paisId);
                        using (var reader = cmd.ExecuteReader())
                        {
                            while (reader.Read())
                            {
                                var track = new Track
                                {
                                    Id = reader.GetInt32(0),
                                    Title = reader.IsDBNull(1) ? "Sem Título" : reader.GetString(1),
                                    FilePath = reader.IsDBNull(2) ? string.Empty : reader.GetString(2),
                                    BandId = reader.IsDBNull(4) ? 0 : reader.GetInt32(4),
                                    BandName = reader.IsDBNull(5) ? "Desconhecida" : reader.GetString(5),
                                    PaisId = reader.IsDBNull(6) ? (int?)null : reader.GetInt32(6),
                                    PaisNome = reader.IsDBNull(7) ? null : reader.GetString(7),
                                    CutIni = reader.IsDBNull(8) ? -1 : Convert.ToInt32(reader["CutIni"]),
                                    CutFim = reader.IsDBNull(9) ? -1 : Convert.ToInt32(reader["CutFim"]),
                                    VideoPath = reader.IsDBNull(10) ? null : reader.GetString(10),
                                    EqualizacaoPresetId = Convert.ToInt32(reader[11]),
                                    EqualizacaoAtiva = Convert.ToInt32(reader[12]) != 0,
                                    Vez = Convert.ToInt32(reader[23]),
                                    Pular = Convert.ToInt32(reader[24]),
                                    Pulado = Convert.ToInt32(reader[25]),
                                    MaxVol = NormalizarMaxVolNullable(LerDoubleNullable(reader, "MaxVol")),
                                    LastPlayedAt = LerDataHora(reader["TocadoEmG"]),
                                    LoudnessLufs = LerDoubleNullable(reader, "LoudnessLufs"),
                                    TruePeakDb = LerDoubleNullable(reader, "TruePeakDb"),
                                    LoudnessAnalysisVersion = LerIntNullable(reader, "LoudnessAnalysisVersion"),
                                    LoudnessAnalyzedAt = LerDataHora(reader["LoudnessAnalyzedAt"])
                                };
                                string duration = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
                                if (TimeSpan.TryParse(duration, out TimeSpan parsedDuration))
                                    track.Duration = parsedDuration;

                                track.EqualizacaoBandas = Enumerable.Range(0, 10)
                                    .Select(index => Convert.ToInt32(reader[13 + index]))
                                    .ToArray();
                                tracks.Add(track);
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[REPO_ERRO] GetTracksByPaisId paisId={paisId}: {ex.Message}");
            }

            return tracks;
        }

        public HashSet<int> GetTrackIdsByPlaylist(int playlistId)
        {
            var ids = new HashSet<int>();
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT Musica FROM LisMus WHERE Lista = @listaId", conn))
                {
                    cmd.Parameters.AddWithValue("@listaId", playlistId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            ids.Add(reader.GetInt32(0));
                        }
                    }
                }
            }

            return ids;
        }

        public List<Track> GetTracksByPlaylistForManagement(int playlistId)
        {
            var tracks = new List<Track>();
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT m.ID, m.Nome, m.Lugar, b.ID as BandId, b.Nome as BandName
                               FROM Musica m
                               LEFT JOIN Banda b ON m.Banda = b.ID
                               JOIN LisMus lm ON m.ID = lm.Musica
                               WHERE lm.Lista = @listaId
                               ORDER BY b.Nome ASC, m.Nome ASC";

                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@listaId", playlistId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            tracks.Add(new Track
                            {
                                Id = reader.GetInt32(0),
                                Title = reader.IsDBNull(1) ? "Sem Título" : reader.GetString(1),
                                FilePath = reader.IsDBNull(2) ? "" : reader.GetString(2),
                                BandId = reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                                BandName = reader.IsDBNull(4) ? "Desconhecida" : reader.GetString(4)
                            });
                        }
                    }
                }
            }

            return tracks;
        }

        public void ReplaceTracksInPlaylist(int playlistId, IEnumerable<int> trackIds)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var transaction = conn.BeginTransaction())
                {
                    using (var deleteCmd = new SQLiteCommand("DELETE FROM LisMus WHERE Lista = @listaId", conn, transaction))
                    {
                        deleteCmd.Parameters.AddWithValue("@listaId", playlistId);
                        deleteCmd.ExecuteNonQuery();
                    }

                    var idsUnicos = new HashSet<int>(trackIds);
                    foreach (int trackId in idsUnicos)
                    {
                        using (var insertCmd = new SQLiteCommand("INSERT INTO LisMus (Lista, Musica, JaTocou, PosLista) VALUES (@lista, @musica, 0, 0)", conn, transaction))
                        {
                            insertCmd.Parameters.AddWithValue("@lista", playlistId);
                            insertCmd.Parameters.AddWithValue("@musica", trackId);
                            insertCmd.ExecuteNonQuery();
                        }
                    }

                    transaction.Commit();
                }
            }
        }

        public void DeletePlaylist(int playlistId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var transaction = conn.BeginTransaction())
                {
                    using (var deleteLinksCmd = new SQLiteCommand("DELETE FROM LisMus WHERE Lista = @listaId", conn, transaction))
                    {
                        deleteLinksCmd.Parameters.AddWithValue("@listaId", playlistId);
                        deleteLinksCmd.ExecuteNonQuery();
                    }

                    using (var deletePlaylistCmd = new SQLiteCommand("DELETE FROM Lista WHERE ID = @listaId", conn, transaction))
                    {
                        deletePlaylistCmd.Parameters.AddWithValue("@listaId", playlistId);
                        deletePlaylistCmd.ExecuteNonQuery();
                    }

                    transaction.Commit();
                }
            }
        }

        public List<Playlist> GetPlaylistsByMusicaId(int musicaId)
        {
            var list = new List<Playlist>();
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT l.ID, l.Nome FROM Lista l 
                        JOIN LisMus lm ON l.ID = lm.Lista 
                        WHERE lm.Musica = @musId";
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@musId", musicaId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            list.Add(new Playlist { Id = reader.GetInt32(0), Name = reader.GetString(1) });
                        }
                    }
                }
            }
            return list;
        }

        public List<Playlist> GetPlaylistsNormaisByMusicaId(int musicaId, int aEscolherId)
        {
            var list = new List<Playlist>();
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                const string sql = @"SELECT DISTINCT l.ID, l.Nome
                                     FROM Lista l
                                     JOIN LisMus lm ON lm.Lista = l.ID
                                     WHERE lm.Musica = @musicaId
                                       AND l.ID <> @aEscolherId
                                       AND UPPER(TRIM(COALESCE(l.Nome, ''))) <> 'AESCOLHER'
                                     ORDER BY l.ID";
                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@musicaId", musicaId);
                    cmd.Parameters.AddWithValue("@aEscolherId", aEscolherId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        while (reader.Read())
                            list.Add(new Playlist { Id = reader.GetInt32(0), Name = reader.GetString(1) });
                    }
                }
            }
            return list;
        }

        public bool RemoverVinculoMusicaDaListaSeExistir(int musicaId, int listaId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand(
                    "DELETE FROM LisMus WHERE Musica = @musicaId AND Lista = @listaId", conn))
                {
                    cmd.Parameters.AddWithValue("@musicaId", musicaId);
                    cmd.Parameters.AddWithValue("@listaId", listaId);
                    return cmd.ExecuteNonQuery() > 0;
                }
            }
        }

        public bool TrackEstaEmMaisDeUmaLista(int trackId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                const string sql = @"SELECT COUNT(DISTINCT Lista)
                                     FROM LisMus
                                     WHERE Musica = @trackId";

                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@trackId", trackId);
                    var result = cmd.ExecuteScalar();
                    int count = result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
                    return count > 1;
                }
            }
        }

        public void LimparMusicaDeTodasPlaylists(int musicaId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("DELETE FROM LisMus WHERE Musica = @musId", conn))
                {
                    cmd.Parameters.AddWithValue("@musId", musicaId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void RemoverMusicaDaLista(int musicaId, int listaId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("DELETE FROM LisMus WHERE Musica = @musId AND Lista = @listId", conn))
                {
                    cmd.Parameters.AddWithValue("@musId", musicaId);
                    cmd.Parameters.AddWithValue("@listId", listaId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        /// <summary>
        /// ObtÂ‚m todas as bandas cadastradas, ordenadas alfabeticamente
        /// </summary>
        public List<Band> GetAllBands()
        {
            var bands = new List<Band>();
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT ID, Nome FROM Banda ORDER BY Nome", conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        bands.Add(new Band 
                        { 
                            Id = reader.GetInt32(0), 
                            Name = reader.IsDBNull(1) ? "Desconhecida" : reader.GetString(1) 
                        });
                    }
                }
            }
            return bands;
        }

        /// <summary>
        /// Atualiza a banda de uma mÂ£sica especÂ¡fica no banco de dados
        /// </summary>
        public void UpdateTrackBand(int trackId, int newBandId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("UPDATE Musica SET Banda = @banda WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@banda", newBandId);
                    cmd.Parameters.AddWithValue("@id", trackId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public string GetTrackYouTubeUrl(int trackId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT YouTubeUrl FROM Musica WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@id", trackId);
                    var result = cmd.ExecuteScalar();
                    return result == null || result == DBNull.Value ? null : result.ToString();
                }
            }
        }

        public void UpdateTrackYouTubeUrl(int trackId, string youtubeUrl)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("UPDATE Musica SET YouTubeUrl = @url WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@url", string.IsNullOrWhiteSpace(youtubeUrl) ? (object)DBNull.Value : youtubeUrl.Trim());
                    cmd.Parameters.AddWithValue("@id", trackId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public string GetTrackVideoPath(int trackId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT VideoPath FROM Musica WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@id", trackId);
                    var result = cmd.ExecuteScalar();
                    return result == null || result == DBNull.Value ? null : result.ToString();
                }
            }
        }

        public void UpdateTrackVideoPath(int trackId, string videoPath)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("UPDATE Musica SET VideoPath = @path WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@path", string.IsNullOrWhiteSpace(videoPath) ? (object)DBNull.Value : videoPath.Trim());
                    cmd.Parameters.AddWithValue("@id", trackId);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        /// <summary>
        /// ObtÂŽm o nome da banda pelo ID
        /// </summary>
        public void DeleteBandIfUnused(int bandId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();

                using (var checkCmd = new SQLiteCommand("SELECT COUNT(*) FROM Musica WHERE Banda = @id", conn))
                {
                    checkCmd.Parameters.AddWithValue("@id", bandId);
                    long total = (long)checkCmd.ExecuteScalar();
                    if (total > 0) return;
                }

                using (var deleteCmd = new SQLiteCommand("DELETE FROM Banda WHERE ID = @id", conn))
                {
                    deleteCmd.Parameters.AddWithValue("@id", bandId);
                    deleteCmd.ExecuteNonQuery();
                }
            }
        }

        public string GetBandNameById(int bandId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("SELECT Nome FROM Banda WHERE ID = @id", conn))
                {
                    cmd.Parameters.AddWithValue("@id", bandId);
                    var result = cmd.ExecuteScalar();
                    return result != null ? result.ToString() : "Desconhecida";
                }
            }
        }

        public Band GetBandById(int bandId)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"SELECT b.ID, b.Nome, b.Pais AS PaisId, p.Nome AS PaisNome
                               FROM Banda b
                               LEFT JOIN Pais p ON b.Pais = p.ID
                               WHERE b.ID = @id";

                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@id", bandId);
                    using (var reader = cmd.ExecuteReader())
                    {
                        if (!reader.Read())
                        {
                            return null;
                        }

                        return new Band
                        {
                            Id = reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                            Name = reader.IsDBNull(1) ? null : reader.GetString(1),
                            PaisId = reader.IsDBNull(2) ? (int?)null : reader.GetInt32(2),
                            PaisNome = reader.IsDBNull(3) ? null : reader.GetString(3)
                        };
                    }
                }
            }
        }

        private void EnsureEqualizacaoColumn()
        {
            if (_equalizacaoColumnChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                if (!ColumnExists(conn, "Musica", "Equalizacao"))
                {
                    using (var alterCmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN Equalizacao INTEGER NULL DEFAULT 0", conn))
                    {
                        alterCmd.ExecuteNonQuery();
                    }
                }
            }

            _equalizacaoColumnChecked = true;
        }

        private void EnsureEqualizacaoAtivaColumn()
        {
            if (_equalizacaoAtivaColumnChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                if (!ColumnExists(conn, "Musica", "EqualizacaoAtiva"))
                {
                    using (var alterCmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN EqualizacaoAtiva INTEGER NOT NULL DEFAULT 1", conn))
                    {
                        alterCmd.ExecuteNonQuery();
                    }
                }
            }

            _equalizacaoAtivaColumnChecked = true;
        }

        private void EnsureEqualizacaoBandasColumns()
        {
            if (_equalizacaoBandasChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                for (int i = 0; i < EqualizerPreset.BandCount; i++)
                {
                    string nomeColuna = "EqMus" + i;
                    if (!ColumnExists(conn, "Musica", nomeColuna))
                    {
                        using (var alterCmd = new SQLiteCommand($"ALTER TABLE Musica ADD COLUMN {nomeColuna} INTEGER NOT NULL DEFAULT 0", conn))
                        {
                            alterCmd.ExecuteNonQuery();
                        }
                    }
                }
            }

            _equalizacaoBandasChecked = true;
        }

        private void EnsureFilePathCompatibilityColumn()
        {
            if (_filePathCompatibilityColumnChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                if (!ColumnExists(conn, "Musica", "FilePath"))
                {
                    using (var alterCmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN FilePath TEXT NULL", conn))
                    {
                        alterCmd.ExecuteNonQuery();
                    }
                }

                using (var syncCmd = new SQLiteCommand("UPDATE Musica SET FilePath = Lugar WHERE (FilePath IS NULL OR FilePath = '') AND Lugar IS NOT NULL", conn))
                {
                    syncCmd.ExecuteNonQuery();
                }
            }

            _filePathCompatibilityColumnChecked = true;
        }

        private void EnsureTocadoEmGColumn()
        {
            if (_tocadoEmGColumnChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                if (!ColumnExists(conn, "Musica", "TocadoEmG"))
                {
                    using (var alterCmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN TocadoEmG TEXT NULL", conn))
                    {
                        alterCmd.ExecuteNonQuery();
                    }
                }
            }

            _tocadoEmGColumnChecked = true;
        }

        private void EnsureMaxVolColumns()
        {
            if (_maxVolColumnsChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();

                if (!ColumnExists(conn, "Musica", "MaxVol"))
                {
                    using (var alterCmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN MaxVol REAL NULL", conn))
                    {
                        alterCmd.ExecuteNonQuery();
                    }
                }

                if (!ColumnExists(conn, "Lista", "MinMaxVol"))
                {
                    using (var alterCmd = new SQLiteCommand("ALTER TABLE Lista ADD COLUMN MinMaxVol REAL NULL", conn))
                    {
                        alterCmd.ExecuteNonQuery();
                    }
                }
            }

            _maxVolColumnsChecked = true;
        }

        private void EnsureLoudnessColumns()
        {
            if (_loudnessColumnsChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();

                if (!ColumnExists(conn, "Musica", "LoudnessLufs"))
                {
                    using (var cmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN LoudnessLufs REAL NULL", conn))
                        cmd.ExecuteNonQuery();
                }

                if (!ColumnExists(conn, "Musica", "TruePeakDb"))
                {
                    using (var cmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN TruePeakDb REAL NULL", conn))
                        cmd.ExecuteNonQuery();
                }

                if (!ColumnExists(conn, "Musica", "LoudnessAnalysisVersion"))
                {
                    using (var cmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN LoudnessAnalysisVersion INTEGER NULL", conn))
                        cmd.ExecuteNonQuery();
                }

                if (!ColumnExists(conn, "Musica", "LoudnessAnalyzedAt"))
                {
                    using (var cmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN LoudnessAnalyzedAt TEXT NULL", conn))
                        cmd.ExecuteNonQuery();
                }
            }

            _loudnessColumnsChecked = true;
        }

        private void EnsureMaxVolLegacyValuesFixed()
        {
            if (_maxVolLegacyValuesChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();

                using (var cmd = new SQLiteCommand("UPDATE Musica SET MaxVol = NULL WHERE MaxVol IS NOT NULL AND MaxVol >= @limiteInvalido", conn))
                {
                    cmd.Parameters.AddWithValue("@limiteInvalido", MaxVolInvalidLegacyThreshold);
                    cmd.ExecuteNonQuery();
                }

                using (var cmd = new SQLiteCommand("UPDATE Lista SET MinMaxVol = NULL WHERE MinMaxVol IS NOT NULL AND MinMaxVol >= @limiteInvalido", conn))
                {
                    cmd.Parameters.AddWithValue("@limiteInvalido", MaxVolInvalidLegacyThreshold);
                    cmd.ExecuteNonQuery();
                }
            }

            _maxVolLegacyValuesChecked = true;
        }

        private static int[] LerBandasMusica(SQLiteDataReader reader, int startIndex)
        {
            var bandas = EqualizerPreset.CreateFlatBands();
            for (int i = 0; i < EqualizerPreset.BandCount; i++)
            {
                bandas[i] = reader.IsDBNull(startIndex + i) ? 0 : reader.GetInt32(startIndex + i);
            }

            return bandas;
        }

        private static int[] NormalizarBandas(int[] bandas)
        {
            var normalizado = EqualizerPreset.CreateFlatBands();
            if (bandas == null)
            {
                return normalizado;
            }

            for (int i = 0; i < normalizado.Length && i < bandas.Length; i++)
            {
                normalizado[i] = Math.Max(-12, Math.Min(12, bandas[i]));
            }

            return normalizado;
        }

        private static DateTime? LerDataHora(object valor)
        {
            if (valor == null || valor == DBNull.Value) return null;
            if (DateTime.TryParse(valor.ToString(), out DateTime data)) return data;
            return null;
        }

        private static double? LerDoubleNullable(SQLiteDataReader reader, string columnName)
        {
            if (reader == null || string.IsNullOrWhiteSpace(columnName)) return null;
            object valor = null;
            try
            {
                valor = reader[columnName];
            }
            catch
            {
                return null;
            }

            if (valor == null || valor == DBNull.Value) return null;
            if (double.TryParse(valor.ToString(), out double resultado)) return resultado;
            return null;
        }

        private static int? LerIntNullable(SQLiteDataReader reader, string columnName)
        {
            if (reader == null || string.IsNullOrWhiteSpace(columnName)) return null;
            object valor = null;
            try
            {
                valor = reader[columnName];
            }
            catch
            {
                return null;
            }

            if (valor == null || valor == DBNull.Value) return null;
            return int.TryParse(valor.ToString(), out int resultado) ? resultado : (int?)null;
        }

        private static double? NormalizarMaxVolNullable(double? valor)
        {
            if (!valor.HasValue) return null;
            if (valor.Value >= MaxVolInvalidLegacyThreshold) return null;
            return valor;
        }

        private void EnsurePrefetsTable()
        {
            if (_prefetsTableChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = @"CREATE TABLE IF NOT EXISTS Prefets (
                                   ID INTEGER PRIMARY KEY,
                                   Nome TEXT,
                                   eq0 INTEGER,
                                   eq1 INTEGER,
                                   eq2 INTEGER,
                                   eq3 INTEGER,
                                   eq4 INTEGER,
                                   eq5 INTEGER,
                                   eq6 INTEGER,
                                   eq7 INTEGER,
                                   eq8 INTEGER,
                                   eq9 INTEGER,
                                   idPerfil INTEGER
                               )";

                using (var cmd = new SQLiteCommand(sql, conn))
                {
                    cmd.ExecuteNonQuery();
                }
            }

            _prefetsTableChecked = true;
        }

        private bool ColumnExists(SQLiteConnection conn, string tableName, string columnName)
        {
            using (var cmd = new SQLiteCommand("PRAGMA table_info(" + tableName + ")", conn))
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    string nomeColuna = reader["name"]?.ToString();
                    if (string.Equals(nomeColuna, columnName, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private void EnsureYoutubeColumn()
        {
            if (_youtubeColumnChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("PRAGMA table_info(Musica)", conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        string nomeColuna = reader["name"]?.ToString();
                        if (string.Equals(nomeColuna, "YouTubeUrl", StringComparison.OrdinalIgnoreCase))
                        {
                            _youtubeColumnChecked = true;
                            return;
                        }
                    }
                }

                using (var alterCmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN YouTubeUrl TEXT NULL", conn))
                {
                    alterCmd.ExecuteNonQuery();
                }
            }

            _youtubeColumnChecked = true;
        }

        private void EnsureVideoColumn()
        {
            if (_videoColumnChecked) return;

            using (var conn = Database.GetConnection())
            {
                conn.Open();
                using (var cmd = new SQLiteCommand("PRAGMA table_info(Musica)", conn))
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        string nomeColuna = reader["name"]?.ToString();
                        if (string.Equals(nomeColuna, "VideoPath", StringComparison.OrdinalIgnoreCase))
                        {
                            _videoColumnChecked = true;
                            return;
                        }
                    }
                }

                using (var alterCmd = new SQLiteCommand("ALTER TABLE Musica ADD COLUMN VideoPath TEXT NULL", conn))
                {
                    alterCmd.ExecuteNonQuery();
                }
            }

            _videoColumnChecked = true;
        }

        #endregion

        public int IncrementarPular(int trackId)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();

                using (var command = new SQLiteCommand("UPDATE Musica SET Pular = COALESCE(Pular, 0) + 1 WHERE ID = @Id", connection))
                {
                    command.Parameters.AddWithValue("@Id", trackId);
                    int linhas = command.ExecuteNonQuery();
                    Debug.WriteLine($"[PERSIST] IncrementarPular trackId={trackId} linhas={linhas}");
                }

                using (var query = new SQLiteCommand("SELECT COALESCE(Pular, 0) FROM Musica WHERE ID = @Id", connection))
                {
                    query.Parameters.AddWithValue("@Id", trackId);
                    object result = query.ExecuteScalar();
                    int valorBanco = result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
                    Debug.WriteLine($"[PERSIST] IncrementarPular trackId={trackId} valorBancoNovo={valorBanco}");
                    return valorBanco;
                }
            }
        }

        public int IncrementarPulado(int trackId)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();

                using (var command = new SQLiteCommand("UPDATE Musica SET Pulado = COALESCE(Pulado, 0) + 1 WHERE ID = @Id", connection))
                {
                    command.Parameters.AddWithValue("@Id", trackId);
                    int linhas = command.ExecuteNonQuery();
                    Debug.WriteLine($"[PERSIST] IncrementarPulado trackId={trackId} linhas={linhas}");
                }

                using (var query = new SQLiteCommand("SELECT COALESCE(Pulado, 0) FROM Musica WHERE ID = @Id", connection))
                {
                    query.Parameters.AddWithValue("@Id", trackId);
                    object result = query.ExecuteScalar();
                    int valorBanco = result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
                    Debug.WriteLine($"[PERSIST] IncrementarPulado trackId={trackId} novoBanco={valorBanco}");
                    return valorBanco;
                }
            }
        }

        public int ResetarPulado(int trackId)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();

                using (var command = new SQLiteCommand("UPDATE Musica SET Pulado = 0 WHERE ID = @Id", connection))
                {
                    command.Parameters.AddWithValue("@Id", trackId);
                    int linhas = command.ExecuteNonQuery();
                    Debug.WriteLine($"[PERSIST] ResetarPulado trackId={trackId} linhas={linhas}");
                }

                using (var query = new SQLiteCommand("SELECT COALESCE(Pulado, 0) FROM Musica WHERE ID = @Id", connection))
                {
                    query.Parameters.AddWithValue("@Id", trackId);
                    object result = query.ExecuteScalar();
                    int valorBanco = result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result);
                    Debug.WriteLine($"[PERSIST] ResetarPulado trackId={trackId} valorBancoNovo={valorBanco}");
                    return valorBanco;
                }
            }
        }

        public void TocaMenos(int trackId)
        {
            IncrementarPular(trackId);
        }

        public bool RenomearMusica(Track track, string novoNome)
        {
            try
            {
                // 1. Prepara os caminhos fÃ­sicos
                string diretorio = System.IO.Path.GetDirectoryName(track.FilePath);
                string extensao = System.IO.Path.GetExtension(track.FilePath);

                // Remove caracteres invÃ¡lidos que o usuÃ¡rio possa ter digitado (ex: ? \ / : *)
                string nomeLimpo = string.Join("_", novoNome.Split(System.IO.Path.GetInvalidFileNameChars()));

                string novoCaminhoFisico = System.IO.Path.Combine(diretorio, nomeLimpo + extensao);

                // 2. Renomeia fisicamente no Windows
                if (track.FilePath != novoCaminhoFisico)
                {
                    if (System.IO.File.Exists(novoCaminhoFisico))
                    {
                        throw new Exception("Já existe uma música com este nome na pasta.");
                    }
                    System.IO.File.Move(track.FilePath, novoCaminhoFisico);
                }

                // 3. Atualiza no Banco de Dados (Nome da mÃºsica e o novo Caminho/Lugar)
                using (var connection = Database.GetConnection())
                {
                    connection.Open();
                    string sql = "UPDATE Musica SET Nome = @Nome, Lugar = @Lugar WHERE ID = @Id";

                    using (var command = new SQLiteCommand(sql, connection))
                    {
                        command.Parameters.AddWithValue("@Nome", novoNome);
                        command.Parameters.AddWithValue("@Lugar", novoCaminhoFisico);
                        command.Parameters.AddWithValue("@Id", track.Id);
                        command.ExecuteNonQuery();
                    }
                }

                // 4. Atualiza o objeto em memÃ³ria para nÃ£o precisar recarregar o banco
                track.Title = novoNome;
                track.FilePath = novoCaminhoFisico;

                return true; // Sucesso!
            }
            catch (System.IO.IOException)
            {
                // Erro clÃ¡ssico: O arquivo estÃ¡ em uso (ex: sendo tocado agora mesmo)
                System.Windows.Forms.MessageBox.Show("Não é possível renomear a música enquanto ela está tocando.", "Arquivo em uso");
                return false;
            }
            catch (Exception ex)
            {
                System.Windows.Forms.MessageBox.Show($"Erro ao renomear: {ex.Message}", "Erro");
                return false;
            }
        }

        // MÃ‰TODO 1: Chamado quando o usuÃ¡rio dÃ¡ ENTER na Grid
        public void AgendarRenomeacao(int trackId, string novoNome)
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();

                // 1. Atualiza o NOME no banco principal para a interface do rÃ¡dio jÃ¡ refletir a mudanÃ§a
                string sqlUpdate = "UPDATE Musica SET Nome = @Nome WHERE ID = @Id";
                using (var cmd = new SQLiteCommand(sqlUpdate, connection))
                {
                    cmd.Parameters.AddWithValue("@Nome", novoNome);
                    cmd.Parameters.AddWithValue("@Id", trackId);
                    cmd.ExecuteNonQuery();
                }

                // 2. Coloca na fila para o arquivo fÃ­sico ser renomeado no prÃ³ximo boot
                string sqlInsert = "INSERT INTO Renomear (ID, Nome) VALUES (@Id, @Nome)";
                using (var cmd = new SQLiteCommand(sqlInsert, connection))
                {
                    cmd.Parameters.AddWithValue("@Id", trackId);
                    cmd.Parameters.AddWithValue("@Nome", novoNome);
                    cmd.ExecuteNonQuery();
                }
            }
        }

        // MÃ‰TODO 2: Chamado quando o rÃ¡dio abre (equivalente ao RenomearArquivos do VB6)
        public void ProcessarRenomeacoesPendentes()
        {
            using (var connection = Database.GetConnection())
            {
                connection.Open();

                // Fazemos um JOIN para pegar o Lugar atual da mÃºsica
                string sqlSelect = "SELECT r.ID, r.Nome, m.Lugar FROM Renomear r INNER JOIN Musica m ON r.ID = m.ID";
                var idsConcluidos = new System.Collections.Generic.List<int>();

                using (var command = new SQLiteCommand(sqlSelect, connection))
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        int id = Convert.ToInt32(reader["ID"]);
                        string novoNome = reader["Nome"].ToString();
                        string lugarAtual = reader["Lugar"].ToString();

                        if (System.IO.File.Exists(lugarAtual))
                        {
                            try
                            {
                                // Prepara o novo caminho fÃ­sico
                                string diretorio = System.IO.Path.GetDirectoryName(lugarAtual);
                                string extensao = System.IO.Path.GetExtension(lugarAtual);
                                string nomeLimpo = string.Join("_", novoNome.Split(System.IO.Path.GetInvalidFileNameChars()));
                                string novoCaminho = System.IO.Path.Combine(diretorio, nomeLimpo + extensao);

                                if (lugarAtual != novoCaminho && !System.IO.File.Exists(novoCaminho))
                                {
                                    // Move o arquivo fisicamente
                                    System.IO.File.Move(lugarAtual, novoCaminho);

                                    // Atualiza o novo 'Lugar' na tabela Musica
                                    string sqlUpdate = "UPDATE Musica SET Lugar = @Lugar WHERE ID = @Id";
                                    using (var cmdUpdate = new SQLiteCommand(sqlUpdate, connection))
                                    {
                                        cmdUpdate.Parameters.AddWithValue("@Lugar", novoCaminho);
                                        cmdUpdate.Parameters.AddWithValue("@Id", id);
                                        cmdUpdate.ExecuteNonQuery();
                                    }
                                }

                                // Marca como sucesso para deletar da fila
                                idsConcluidos.Add(id);
                            }
                            catch (Exception ex)
                            {
                                LogService.GravarErro($"Processar Fila Renomear (ID: {id})", ex);
                                // Se falhar (ex: bloqueado), ele NÃƒO entra na lista de concluÃ­dos
                                // e tenta de novo no prÃ³ximo boot.
                            }
                        }
                        else
                        {
                            // Se o arquivo original nÃ£o existe mais no disco, tira da fila para nÃ£o travar
                            idsConcluidos.Add(id);
                        }
                    }
                }

                // Limpa as tarefas concluÃ­das da tabela Renomear
                foreach (int id in idsConcluidos)
                {
                    string sqlDelete = "DELETE FROM Renomear WHERE ID = @Id";
                    using (var cmdDel = new SQLiteCommand(sqlDelete, connection))
                    {
                        cmdDel.Parameters.AddWithValue("@Id", id);
                        cmdDel.ExecuteNonQuery();
                    }
                }
            }
        }

        public bool ExistePorCaminho(string filePath)
        {
            using (var conn = Database.GetConnection())
            {
                conn.Open();
                string sql = "SELECT COUNT(1) FROM Musica WHERE Lugar = @path OR FilePath = @path";
                using (var cmd = new System.Data.SQLite.SQLiteCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@path", filePath);
                    long count = (long)cmd.ExecuteScalar();
                    return count > 0;
                }
            }
        }

    }
}
