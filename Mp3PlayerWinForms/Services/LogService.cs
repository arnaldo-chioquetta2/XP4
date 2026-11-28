using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using XP3.Models;

namespace XP3.Services
{
    public static class LogService
    {
        private static string caminhoLog = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "erro_visualizador.txt");
        private static readonly object syncDiagnostico = new object();
        private static DiagnosticListener listenerDiagnostico;
        private static readonly string diretorioDiagnostico = AppDomain.CurrentDomain.BaseDirectory;
        private static readonly string caminhoDiagnostico = Path.Combine(diretorioDiagnostico, "XP3_diagnostico.log");
        private static readonly string pastaLogs = Path.Combine(Path.GetDirectoryName(caminhoDiagnostico), "logs");
        private static readonly string caminhoDataAtiva = caminhoDiagnostico + ".date";
        private static readonly string caminhoMigracao = caminhoDiagnostico + ".migration-v1";
        private static DateTime? dataAtiva;
        private static readonly Regex timestampRegistro = new Regex("^(?<date>\\d{4}-\\d{2}-\\d{2}) \\d{2}:\\d{2}:\\d{2}\\.\\d{3} ", RegexOptions.Compiled);

        public static string CaminhoDiagnostico => caminhoDiagnostico;

        public static void InicializarDiagnostico()
        {
            try
            {
                lock (syncDiagnostico)
                {
                    if (listenerDiagnostico != null) return;
                    listenerDiagnostico = new DiagnosticListener();
                    System.Diagnostics.Debug.Listeners.Add(listenerDiagnostico);
                    DateTime hoje = DateTime.Now.Date;
                    Directory.CreateDirectory(Path.GetDirectoryName(caminhoDiagnostico));
                    InicializarRotacao(hoje);
                    RotacionarSeNecessario(hoje);
                    LimparLogsAntigos(hoje);
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[LOG-ROTATION] Inicialização falhou: " + ex.Message); }
        }

        public static void GarantirArquivoDiagnostico()
        {
            try
            {
                lock (syncDiagnostico)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(caminhoDiagnostico));
                    InicializarRotacao(DateTime.Now.Date);
                    if (!File.Exists(caminhoDiagnostico))
                        File.WriteAllText(caminhoDiagnostico, "XP3 - LOG DE DIAGNÓSTICO" + Environment.NewLine, Encoding.UTF8);
                    RotacionarSeNecessario(DateTime.Now.Date);
                    LimparLogsAntigos(DateTime.Now.Date);
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[LOG-ROTATION] GarantirArquivo falhou: " + ex.Message); }
        }

        private static void GravarDiagnostico(string mensagem)
        {
            try
            {
                lock (syncDiagnostico)
                {
                    DateTime agora = DateTime.Now;
                    DateTime hoje = agora.Date;
                    Directory.CreateDirectory(Path.GetDirectoryName(caminhoDiagnostico));
                    InicializarRotacao(hoje);
                    RotacionarSeNecessario(hoje);
                    string registro = $"{agora:yyyy-MM-dd HH:mm:ss.fff} {mensagem}{Environment.NewLine}";
                    File.AppendAllText(caminhoDiagnostico, registro, new UTF8Encoding(false));
                    SalvarDataAtiva(hoje);
                }
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[LOG-ROTATION] Gravação falhou: " + ex.Message); }
        }

        private static void InicializarRotacao(DateTime hoje)
        {
            if (dataAtiva.HasValue) return;
            Directory.CreateDirectory(pastaLogs);
            if (!File.Exists(caminhoMigracao) && File.Exists(caminhoDiagnostico))
                MigrarLogLegado(hoje);

            DateTime lida;
            if (File.Exists(caminhoDataAtiva) && DateTime.TryParseExact(File.ReadAllText(caminhoDataAtiva).Trim(), "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out lida))
                dataAtiva = lida.Date;
            else
                dataAtiva = DescobrirDataMaisRecente(caminhoDiagnostico) ?? hoje;
            SalvarDataAtiva(dataAtiva.Value);
            LimparLogsAntigos(hoje);
        }

        private static void MigrarLogLegado(DateTime hoje)
        {
            string original = File.ReadAllText(caminhoDiagnostico, Encoding.UTF8);
            var porData = new Dictionary<DateTime, StringBuilder>();
            var semData = new StringBuilder();
            DateTime? dataLinha = null;
            foreach (Match lineMatch in Regex.Matches(original, @"[^\r\n]*(?:\r\n|\n|\r|$)"))
            {
                string linha = lineMatch.Value;
                if (linha.Length == 0) continue;
                Match match = timestampRegistro.Match(linha);
                DateTime parsed;
                if (match.Success && DateTime.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out parsed))
                    dataLinha = parsed.Date;

                if (dataLinha.HasValue)
                {
                    StringBuilder bloco;
                    if (!porData.TryGetValue(dataLinha.Value, out bloco))
                        porData[dataLinha.Value] = bloco = new StringBuilder();
                    bloco.Append(linha);
                }
                else
                    semData.Append(linha);
            }

            foreach (var bloco in porData)
            {
                if (bloco.Key == hoje) continue;
                AppendArchive(bloco.Key, bloco.Value.ToString());
            }
            string conteudoHoje = porData.ContainsKey(hoje) ? porData[hoje].ToString() : string.Empty;
            if (semData.Length > 0)
                AppendUniqueLegacy(semData.ToString());
            string temporario = caminhoDiagnostico + ".migration.tmp";
            File.WriteAllText(temporario, conteudoHoje, new UTF8Encoding(false));
            if (File.Exists(caminhoDiagnostico))
                File.Replace(temporario, caminhoDiagnostico, null);
            else
                File.Move(temporario, caminhoDiagnostico);
            File.WriteAllText(caminhoMigracao, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"), Encoding.UTF8);
            dataAtiva = hoje;
            SalvarDataAtiva(hoje);
        }

        private static DateTime? DescobrirDataMaisRecente(string caminho)
        {
            if (!File.Exists(caminho)) return null;
            DateTime? maisRecente = null;
            foreach (string linha in File.ReadLines(caminho, Encoding.UTF8))
            {
                Match match = timestampRegistro.Match(linha);
                DateTime data;
                if (match.Success && DateTime.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out data)
                    && (!maisRecente.HasValue || data.Date > maisRecente.Value))
                    maisRecente = data.Date;
            }
            return maisRecente;
        }

        private static void RotacionarSeNecessario(DateTime hoje)
        {
            if (!dataAtiva.HasValue || dataAtiva.Value.Date == hoje.Date) return;
            if (File.Exists(caminhoDiagnostico))
            {
                var porData = new Dictionary<DateTime, StringBuilder>();
                var legado = new StringBuilder();
                DateTime? dataLinha = null;
                string ativo = File.ReadAllText(caminhoDiagnostico, Encoding.UTF8);
                foreach (Match lineMatch in Regex.Matches(ativo, @"[^\r\n]*(?:\r\n|\n|\r|$)"))
                {
                    string linha = lineMatch.Value;
                    if (linha.Length == 0) continue;
                    Match match = timestampRegistro.Match(linha);
                    DateTime parsed;
                    if (match.Success && DateTime.TryParseExact(match.Groups["date"].Value, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out parsed))
                        dataLinha = parsed.Date;
                    if (!dataLinha.HasValue) { legado.Append(linha); continue; }
                    StringBuilder bloco;
                    if (!porData.TryGetValue(dataLinha.Value, out bloco)) porData[dataLinha.Value] = bloco = new StringBuilder();
                    bloco.Append(linha);
                }
                foreach (var bloco in porData) AppendArchive(bloco.Key, bloco.Value.ToString());
                if (legado.Length > 0) AppendUniqueLegacy(legado.ToString());
            }
            File.WriteAllText(caminhoDiagnostico, string.Empty, new UTF8Encoding(false));
            dataAtiva = hoje.Date;
            SalvarDataAtiva(hoje.Date);
            LimparLogsAntigos(hoje.Date);
        }

        private static void AppendArchive(DateTime date, string content)
        {
            if (string.IsNullOrEmpty(content)) return;
            Directory.CreateDirectory(pastaLogs);
            string path = Path.Combine(pastaLogs, "XP3_diagnostico_" + date.ToString("yyyy-MM-dd") + ".log");
            if (File.Exists(path))
            {
                string existing = File.ReadAllText(path, Encoding.UTF8);
                if (existing.Contains(content)) return;
                File.AppendAllText(path, content, new UTF8Encoding(false));
                return;
            }
            using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                writer.Write(content);
        }

        private static void AppendUniqueLegacy(string content)
        {
            string path = Path.Combine(pastaLogs, "XP3_diagnostico_legado_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + "_" + Guid.NewGuid().ToString("N") + ".log");
            File.WriteAllText(path, content, new UTF8Encoding(false));
        }

        private static void SalvarDataAtiva(DateTime date)
        {
            string temp = caminhoDataAtiva + ".tmp";
            File.WriteAllText(temp, date.ToString("yyyy-MM-dd"), Encoding.ASCII);
            if (File.Exists(caminhoDataAtiva)) File.Delete(caminhoDataAtiva);
            File.Move(temp, caminhoDataAtiva);
            dataAtiva = date.Date;
        }

        private static void LimparLogsAntigos(DateTime hoje)
        {
            if (!Directory.Exists(pastaLogs)) return;
            DateTime limite = hoje.Date.AddDays(-7);
            foreach (string path in Directory.GetFiles(pastaLogs, "XP3_diagnostico_????-??-??.log", SearchOption.TopDirectoryOnly))
            {
                string name = Path.GetFileName(path);
                string datePart = name.Substring("XP3_diagnostico_".Length, 10);
                DateTime date;
                if (DateTime.TryParseExact(datePart, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out date) && date.Date < limite)
                {
                    try { File.Delete(path); }
                    catch (Exception ex) { System.Diagnostics.Debug.WriteLine("[LOG-ROTATION] Retenção falhou para " + name + ": " + ex.Message); }
                }
            }
        }

        private sealed class DiagnosticListener : System.Diagnostics.TraceListener
        {
            private static readonly string[] marcadores = { "[ESCOLHA-OFF]", "[ESCOLHA-TOGGLE]", "[RESTORE-STARTUP]", "[STARTUP-PLAYLIST]", "[STARTUP-AUTOPLAY]", "[AE-RESTORE-STARTUP]", "[AE-AVISO-30S]", "[AE-AVISO-TRAY]", "[AE-PREVISAO]", "[SCANNER-ATUALIZACAO-UI]", "[AE-PERSIST]", "[AE-PRIMEIRA-ENTRADA]", "[AE-FIM-NATURAL]", "[AE-RETORNO-PROGRAMACAO]", "[AE-REMOCAO-MANUAL]", "[AE-DUPLO-CLIQUE]", "[SCANNER-NOME-ARABE]", "[RESTORE]", "[INDEX-SYNC]" };
            public override void Write(string message) { Persistir(message); }
            public override void WriteLine(string message) { Persistir(message); }
            private static void Persistir(string message)
            {
                if (!string.IsNullOrEmpty(message) && (message.Contains("[SCANNER-IMPORTACAO]") || marcadores.Any(m => message.Contains(m))))
                    GravarDiagnostico(message.TrimEnd('\r', '\n'));
            }
        }

        public static void GravarEventoDiagnostico(string mensagem)
        {
            if (!string.IsNullOrWhiteSpace(mensagem))
                GravarDiagnostico(mensagem.TrimEnd('\r', '\n'));
        }

        public static void GravarErro(string contexto, Exception ex)
        {
            try
            {
                string conteudo = $"\r\n[{DateTime.Now}] ERRO EM {contexto}:\r\n" +
                                 $"Mensagem: {ex.Message}\r\n" +
                                 $"Inner: {ex.InnerException?.Message}\r\n" +
                                 $"{ex.StackTrace}\r\n";
                File.AppendAllText(caminhoLog, conteudo);
                System.Diagnostics.Debug.WriteLine(conteudo);
            }
            catch { }
        }

        public static void GravarInfo(string contexto, string mensagem)
        {
            try
            {
                string conteudo = $"[{DateTime.Now:dd/MM/yyyy HH:mm:ss}] INFO ({contexto}): {mensagem}\r\n";
                File.AppendAllText(caminhoLog, conteudo);
                System.Diagnostics.Debug.WriteLine(conteudo);
            }
            catch { }
        }

    }
}
