using Mp3PlayerWinForms.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using XP3.Data;
using XP3.Models;

namespace XP3.Services
{
    public class FolderScannerService
    {
        private TrackRepository _repo;
        private int _arquivosProcessados = 0;
        private StringBuilder _logFull = new StringBuilder();

        public int UltimasMusicasInseridas { get; private set; }
        public IReadOnlyList<int> UltimosTrackIdsInseridos => _ultimosTrackIdsInseridos;
        public int ArquivosEncontrados { get; private set; }
        public int ArquivosJaExistentes { get; private set; }
        public int ArquivosNovos { get; private set; }
        public int ArquivosAssociadosAEscolher { get; private set; }
        public int FalhasImportacao { get; private set; }
        private readonly List<int> _ultimosTrackIdsInseridos = new List<int>();

        public FolderScannerService()
        {
            _repo = new TrackRepository();
        }

        public void ScanFolder(string folderPath, IProgress<int> progress, IProgress<string> log)
        {
            ScanFolder(folderPath, progress, log, null);
        }

        public void ScanFolder(string folderPath, IProgress<int> progress, IProgress<string> log, int? paisId)
        {
            ScanFolder(folderPath, progress, log, paisId, false);
        }

        public void ScanFolder(string folderPath, IProgress<int> progress, IProgress<string> log, int? paisId, bool simplificacoesArabesConfirmadas)
        {
            UltimasMusicasInseridas = 0;
            _ultimosTrackIdsInseridos.Clear();
            ResetarContadores();
            // Instanciamos o detector para usar durante a varredura
            var detector = new Services.SilenceDetector();

            _arquivosProcessados = 0;
            _logFull.Clear();

            string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "log_scan_local.txt");

            RegistrarLog(log, "=== INICIANDO CATALOGAÇÃO LOCAL (COM AUTO-CUE) ===");
            RegistrarLog(log, $"Pasta selecionada: {folderPath}");
            RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Inicio Pasta={folderPath} Modo=ESCANEAMENTO SimplificarArabe=False");

            int playlistId = _repo.GetOrCreatePlaylist("AEscolher");
            var dirInfo = new DirectoryInfo(folderPath);

            if (!dirInfo.Exists)
            {
                RegistrarLog(log, "ERRO: Pasta não encontrada.");
                return;
            }

            // 1. Processar arquivos na RAIZ
            var rootFiles = dirInfo.GetFiles("*.mp3", SearchOption.TopDirectoryOnly);
            RegistrarLog(log, $"Encontrados {rootFiles.Length} arquivos na raiz.");

            foreach (var file in rootFiles)
            {
                string bandName = "Desconhecida";
                string songTitle = Path.GetFileNameWithoutExtension(file.Name);
                TratarNomeBandaMusica(ref bandName, ref songTitle);

                // ANALISA SILÊNCIO
                int cIni = detector.AnalisarCutIni(file.FullName);
                int cFim = detector.AnalisarCutFim(file.FullName);

                // CHAMA O MÉTODO COM OS 7 PARÂMETROS AGORA
                ProcessFile(file, bandName, songTitle, playlistId, log, cIni, cFim, paisId, simplificacoesArabesConfirmadas);
                progress.Report(5);
            }

            // 2. Processar SUB-PASTAS
            var subDirs = dirInfo.GetDirectories();
            RegistrarLog(log, $"Escaneando {subDirs.Length} sub-pastas...");

            int dirIdx = 0;
            foreach (var dir in subDirs)
            {
                dirIdx++;
                string bandName = dir.Name;
                var files = dir.GetFiles("*.mp3");

                foreach (var file in files)
                {
                    string songTitle = Path.GetFileNameWithoutExtension(file.Name);

                    // ANALISA SILÊNCIO
                    int cIni = detector.AnalisarCutIni(file.FullName);
                    int cFim = detector.AnalisarCutFim(file.FullName);

                    // CHAMA O MÉTODO COM OS 7 PARÂMETROS
                    ProcessFile(file, bandName, songTitle, playlistId, log, cIni, cFim, paisId, simplificacoesArabesConfirmadas);
                }

                int pct = 10 + (int)((double)dirIdx / subDirs.Length * 90);
                progress.Report(pct);
            }

            RegistrarLog(log, $"=== CATALOGAÇÃO FINALIZADA. Total: {_arquivosProcessados} músicas. ===");
            RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Conclusao Encontrados={ArquivosEncontrados} Novos={ArquivosNovos} JaExistentes={ArquivosJaExistentes} AssociadosAEscolher={ArquivosAssociadosAEscolher} Falhas={FalhasImportacao}");
            SalvarLogEmDisco("log_scan_local.txt");
        }

        public void ImportarEscanear(string pastaOrigem, string pastaBase, IProgress<int> progress, IProgress<string> log)
        {
            ImportarEscanear(pastaOrigem, pastaBase, progress, log, null);
        }

        public void ImportarEscanear(string pastaOrigem, string pastaBase, IProgress<int> progress, IProgress<string> log, int? paisId)
        {
            ImportarEscanear(pastaOrigem, pastaBase, progress, log, paisId, false);
        }

        public void ImportarEscanear(string pastaOrigem, string pastaBase, IProgress<int> progress, IProgress<string> log, int? paisId, bool simplificacoesArabesConfirmadas)
        {
            UltimasMusicasInseridas = 0;
            _ultimosTrackIdsInseridos.Clear();
            ResetarContadores();
            // Instanciamos o detector aqui para uso no loop
            var detector = new SilenceDetector();

            _arquivosProcessados = 0;
            _logFull.Clear();

            RegistrarLog(log, "==========================================");
            RegistrarLog(log, "=== INICIANDO IMPORTAÇÃO E MOVIMENTAÇÃO ===");
            RegistrarLog(log, "=== COM ANÁLISE DE AUTO-CUE (SILÊNCIO) ===");
            RegistrarLog(log, "==========================================");

            // 1. Validação
            var dirOrigem = new DirectoryInfo(pastaOrigem);
            if (!dirOrigem.Exists) { RegistrarLog(log, "ERRO CRÍTICO: Pasta origem sumiu."); return; }

            RegistrarLog(log, $"ORIGEM: {dirOrigem.FullName}");
            RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Inicio Pasta={dirOrigem.FullName} Modo=IMPORTACAO SugestoesArabeConfirmadas={simplificacoesArabesConfirmadas}");

            // 2. Define o Destino (Nome da pasta vira nome da Banda)
            string nomeBandaSujo = dirOrigem.Name;
            string nomeBandaLimpo = NormalizarNome(nomeBandaSujo);

            if (string.IsNullOrWhiteSpace(nomeBandaLimpo) || nomeBandaLimpo.Length < 2)
                nomeBandaLimpo = "Importados_" + DateTime.Now.ToString("yyyyMMdd");

            string caminhoDestinoBanda = Path.Combine(pastaBase, nomeBandaLimpo);
            RegistrarLog(log, $"DESTINO (Banda): {caminhoDestinoBanda}");

            if (!Directory.Exists(caminhoDestinoBanda))
            {
                Directory.CreateDirectory(caminhoDestinoBanda);
                RegistrarLog(log, "STATUS: Pasta da banda criada.");
            }
            else
            {
                RegistrarLog(log, "STATUS: Pasta da banda já existe. Mesclando...");
            }

            RegistrarLog(log, "------------------------------------------");

            // 3. Move arquivos e Analisa
            var arquivos = dirOrigem.GetFiles("*.mp3");
            int total = arquivos.Length;
            int contadorNomeRuim = 1;
            RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Descoberta ArquivosEncontrados={total}");
            int playlistId = _repo.GetOrCreatePlaylist("AEscolher");

            for (int i = 0; i < total; i++)
            {
                var arquivo = arquivos[i];
                try
                {
                    // A) Normaliza nome do arquivo
                    string nomeOriginal = Path.GetFileNameWithoutExtension(arquivo.Name);
                    string nomeNormalizado = simplificacoesArabesConfirmadas
                        ? nomeOriginal
                        : NormalizarNome(nomeOriginal);

                    if (string.IsNullOrWhiteSpace(nomeNormalizado) || nomeNormalizado.Replace("_", "").Length == 0)
                        nomeNormalizado = $"Faixa_{contadorNomeRuim++}";

                    string nomeSolicitado = nomeNormalizado + Path.GetExtension(arquivo.Name);
                    string novoNomeComExtensao = simplificacoesArabesConfirmadas
                        ? ArabicFilenameSimplifier.GetFirstAvailableFileName(caminhoDestinoBanda, nomeSolicitado)
                        : nomeNormalizado + ".mp3";
                    string caminhoFinal = Path.Combine(caminhoDestinoBanda, novoNomeComExtensao);

                    // B) Trata duplicidade
                    if (!simplificacoesArabesConfirmadas && File.Exists(caminhoFinal))
                    {
                        int dup = 1;
                        string tempNome = nomeNormalizado;
                        while (File.Exists(caminhoFinal))
                        {
                            nomeNormalizado = $"{tempNome}_{dup++}";
                            caminhoFinal = Path.Combine(caminhoDestinoBanda, nomeNormalizado + ".mp3");
                        }
                        RegistrarLog(log, $"AVISO: Duplicata detectada. Renomeando para {nomeNormalizado}.mp3");
                    }

                    // C) Move fisicamente
                    File.Move(arquivo.FullName, caminhoFinal);
                    RegistrarLog(log, $"[MOVIDO] {Path.GetFileName(caminhoFinal)}");
                    RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=AposPrevia Confirmada={simplificacoesArabesConfirmadas} CaminhoFinal={caminhoFinal}");

                    // --- NOVO: D) ANÁLISE DE SILÊNCIO (AUTO-CUE) ---
                    // Analisamos o arquivo JÁ na pasta de destino para garantir o caminho final
                    RegistrarLog(log, "   -> Analisando silêncio (Auto-Cue)...");

                    int cIni = detector.AnalisarCutIni(caminhoFinal);
                    int cFim = detector.AnalisarCutFim(caminhoFinal);

                    RegistrarLog(log, $"   -> Resultado: Início {cIni}s | Fim {cFim}s");

                    // E) Cataloga no banco
                    var novoFile = new FileInfo(caminhoFinal);
                    string tituloMusica = Path.GetFileNameWithoutExtension(novoFile.Name);

                    // IMPORTANTE: Aqui você precisará ajustar o seu método ProcessFile 
                    // para aceitar os parâmetros cIni e cFim e gravá-los no INSERT do banco.
                    ProcessFile(novoFile, nomeBandaLimpo, tituloMusica, playlistId, log, cIni, cFim, paisId, simplificacoesArabesConfirmadas);

                    progress.Report((int)((double)(i + 1) / total * 100));
                }
                catch (Exception ex)
                {
                    FalhasImportacao++;
                    RegistrarLog(log, $"!!! ERRO AO PROCESSAR '{arquivo.Name}': {ex.Message}");
                    RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Falha Etapa=MovimentacaoOuProcessamento Arquivo={arquivo.FullName} Motivo={ex.Message}");
                }
            }

            RegistrarLog(log, "==========================================");
            RegistrarLog(log, "IMPORTAÇÃO CONCLUÍDA COM SUCESSO.");
            RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Conclusao Encontrados={ArquivosEncontrados} Novos={ArquivosNovos} JaExistentes={ArquivosJaExistentes} AssociadosAEscolher={ArquivosAssociadosAEscolher} Falhas={FalhasImportacao}");
            SalvarLogEmDisco("log_importacao.txt");
        }
        private void TratarNomeBandaMusica(ref string bandName, ref string songTitle)
        {
            if (songTitle.Contains(" - "))
            {
                var parts = songTitle.Split(new[] { " - " }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    bandName = parts[0].Trim();
                    songTitle = parts[1].Trim();
                }
            }
        }

        private void ProcessFile(FileInfo fileInfo, string bandName, string songTitle, int playlistId, IProgress<string> log, int cutIni, int cutFim, int? paisId, bool simplificacoesArabesConfirmadas)
        {
            try
            {
                fileInfo.Refresh();
                ArquivosEncontrados++;
                RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=ProcessFile CaminhoFinal={fileInfo.FullName} Resultado=INICIADO");

                // --- NOVO: VERIFICAÇÃO DE DUPLICIDADE ---
                // Se o caminho do arquivo já existe no banco, não fazemos nada.
                if (_repo.ExistePorCaminho(fileInfo.FullName))
                {
                    ArquivosJaExistentes++;
                    RegistrarLog(log, $"PULADO: '{songTitle}' (Já cadastrado)");
                    RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Persistencia CaminhoFinal={fileInfo.FullName} NovoRegistro=False Resultado=JA_EXISTENTE");
                    return;
                }
                // ----------------------------------------

                _arquivosProcessados++;

                // Normalização de nomes
                TimeSpan duration = TimeSpan.Zero;
                string artistTag = null;
                string titleTag = null;
                try
                {
                    using (var tfile = TagLib.File.Create(fileInfo.FullName))
                    {
                        duration = tfile.Properties.Duration;
                        artistTag = tfile.Tag.FirstPerformer;
                        titleTag = tfile.Tag.Title;
                    }
                }
                catch { }

                if (simplificacoesArabesConfirmadas)
                {
                    if (ArabicFilenameSimplifier.ContainsArabic(artistTag))
                        bandName = ArabicFilenameSimplifier.SimplifyText(artistTag) ?? bandName;
                    if (ArabicFilenameSimplifier.ContainsArabic(titleTag))
                        songTitle = ArabicFilenameSimplifier.SimplifyText(titleTag) ?? songTitle;
                    bandName = ArabicFilenameSimplifier.SimplifyText(bandName) ?? bandName;
                    songTitle = ArabicFilenameSimplifier.SimplifyText(songTitle) ?? songTitle;
                }
                else
                {
                    bandName = NormalizarNome(bandName);
                    songTitle = NormalizarNome(songTitle);
                }

                if (songTitle.StartsWith(bandName, StringComparison.OrdinalIgnoreCase))
                {
                    songTitle = songTitle.Substring(bandName.Length).Trim();
                    songTitle = songTitle.TrimStart(new[] { '-', '_', ' ' });
                }

                if (string.IsNullOrEmpty(songTitle))
                    songTitle = Path.GetFileNameWithoutExtension(fileInfo.Name);

                int bandId = _repo.GetOrInsertBand(bandName, paisId);

                var track = new Track
                {
                    Title = songTitle,
                    BandId = bandId,
                    FilePath = fileInfo.FullName,
                    Duration = duration,
                    CutIni = cutIni,
                    CutFim = cutFim
                };

                int newTrackId = _repo.AddTrack(track);
                ArquivosNovos++;
                RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Persistencia TrackId={newTrackId} NovoRegistro=True Resultado=MUSICA_CRIADA CaminhoFinal={fileInfo.FullName}");
                bool associado = _repo.AddTrackToPlaylist(playlistId, newTrackId);
                if (!associado)
                {
                    FalhasImportacao++;
                    RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=AssociacaoAEscolher TrackId={newTrackId} ListaId={playlistId} Resultado=FALHA");
                    return;
                }

                ArquivosAssociadosAEscolher++;
                UltimasMusicasInseridas++;
                _ultimosTrackIdsInseridos.Add(newTrackId);
                RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=AssociacaoAEscolher TrackId={newTrackId} ListaId={playlistId} Resultado=SUCESSO");

                _logFull.AppendLine($"DB OK: {bandName} | {songTitle} | Cue: {cutIni}s-{cutFim}s");
            }
            catch (Exception ex)
            {
                FalhasImportacao++;
                RegistrarLog(log, $"!!! ERRO NO BANCO para '{fileInfo.Name}': {ex.Message}");
                RegistrarDiagnostico(log, $"[SCANNER-IMPORTACAO] Evento=Falha Etapa=Persistencia Arquivo={fileInfo.FullName} Motivo={ex.Message}");
            }
        }

        private void ResetarContadores()
        {
            ArquivosEncontrados = 0;
            ArquivosJaExistentes = 0;
            ArquivosNovos = 0;
            ArquivosAssociadosAEscolher = 0;
            FalhasImportacao = 0;
        }

        private string NormalizarNome(string nome)
        {
            if (string.IsNullOrWhiteSpace(nome)) return "SemTitulo";

            // Limpa caracteres proibidos em arquivos
            nome = nome.Replace("\"", "'").Replace("/", " ").Replace("\\", " ")
                       .Replace(":", " ").Replace("*", " ").Replace("?", " ")
                       .Replace("<", " ").Replace(">", " ").Replace("|", " ");

            const string letrasValidas = "áàéèêâíìîóòôúùüãõçÁÀÉÈÊÂÍÌÎÓÒÔÚÙÜÃÕÇ0123456789";
            StringBuilder sb = new StringBuilder();

            foreach (char c in nome)
            {
                int codLetra = (int)c;
                if ((codLetra >= 65 && codLetra <= 90) || // A-Z
                    (codLetra >= 97 && codLetra <= 122) || // a-z
                    (codLetra >= 48 && codLetra <= 57) || // 0-9
                    (codLetra == 32) || // Espaço
                    letrasValidas.Contains(c))
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }

            string resultado = sb.ToString().Trim();
            while (resultado.Contains("__")) resultado = resultado.Replace("__", "_");
            if (resultado.StartsWith("0 ")) resultado = resultado.Substring(2).Trim();

            return resultado;
        }

        private void RegistrarLog(IProgress<string> prog, string msg)
        {
            string timestamp = DateTime.Now.ToString("HH:mm:ss");
            string linha = $"[{timestamp}] {msg}";
            _logFull.AppendLine(linha);
            prog?.Report(msg);
        }

        private void RegistrarDiagnostico(IProgress<string> prog, string msg)
        {
            RegistrarLog(prog, msg);
            LogService.GravarEventoDiagnostico(msg);
        }

        private void SalvarLogEmDisco(string nomeArquivo)
        {
            try
            {
                string logPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, nomeArquivo);
                File.WriteAllText(logPath, _logFull.ToString(), Encoding.UTF8);
            }
            catch { }
        }
    }
}
