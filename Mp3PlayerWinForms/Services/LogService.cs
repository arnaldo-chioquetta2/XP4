using System;
using System.IO;
using System.Linq;
using XP3.Models;

namespace XP3.Services
{
    public static class LogService
    {
        private static string caminhoLog = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "erro_visualizador.txt");
        private static readonly object syncDiagnostico = new object();
        private static DiagnosticListener listenerDiagnostico;
        private static readonly string caminhoDiagnostico = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "XP3", "XP3_diagnostico.log");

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
                }
            }
            catch { }
        }

        public static void GarantirArquivoDiagnostico()
        {
            try
            {
                lock (syncDiagnostico)
                {
                    if (File.Exists(caminhoDiagnostico)) return;
                    Directory.CreateDirectory(Path.GetDirectoryName(caminhoDiagnostico));
                    File.WriteAllText(caminhoDiagnostico, "XP3 - LOG DE DIAGNÓSTICO" + Environment.NewLine + "Nenhum evento registrado até o momento." + Environment.NewLine, System.Text.Encoding.UTF8);
                }
            }
            catch { }
        }

        private static void GravarDiagnostico(string mensagem)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(caminhoDiagnostico));
                string registro = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {mensagem}{Environment.NewLine}";
                lock (syncDiagnostico) File.AppendAllText(caminhoDiagnostico, registro, System.Text.Encoding.UTF8);
            }
            catch { }
        }

        private sealed class DiagnosticListener : System.Diagnostics.TraceListener
        {
            private static readonly string[] marcadores = { "[ESCOLHA-OFF]", "[ESCOLHA-TOGGLE]", "[RESTORE-STARTUP]", "[AE-PERSIST]", "[RESTORE]", "[INDEX-SYNC]" };
            public override void Write(string message) { Persistir(message); }
            public override void WriteLine(string message) { Persistir(message); }
            private static void Persistir(string message)
            {
                if (!string.IsNullOrEmpty(message) && marcadores.Any(m => message.Contains(m)))
                    GravarDiagnostico(message.TrimEnd('\r', '\n'));
            }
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
