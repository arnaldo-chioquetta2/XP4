using System;
using XP3.Data;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using XP3.Models;
using XP3.Services;
using System.Text;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace XP3.Forms
{
    public partial class ScannerForm : Form
    {
        private FolderScannerService _scanner;
        private readonly TrackRepository _trackRepo;
        private List<Pais> _paises = new List<Pais>();
        private bool _aplicandoAutocomplete;

        public int UltimasMusicasInseridas => _scanner?.UltimasMusicasInseridas ?? 0;
        public IReadOnlyList<int> UltimosTrackIdsInseridos => _scanner?.UltimosTrackIdsInseridos ?? Array.Empty<int>();

        public ScannerForm()
        {
            InitializeComponent();
            _trackRepo = new TrackRepository();
            _scanner = new FolderScannerService();
            cmbPais.TextUpdate += cmbPais_TextUpdate;
            CarregarPaises(true);
        }

        private void CarregarPaises(bool limparTexto)
        {
            if (cmbPais == null) return;

            string textoAtual = cmbPais.Text;
            _paises = _trackRepo.GetAllPaises();
            _paises.Sort(CompararPaisesParaSugestao);

            var sugestoes = new AutoCompleteStringCollection();
            foreach (Pais pais in _paises)
            {
                sugestoes.Add(pais.Nome);
            }

            cmbPais.DisplayMember = "Nome";
            cmbPais.ValueMember = "Id";
            cmbPais.DataSource = null;
            cmbPais.DataSource = _paises;
            cmbPais.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            cmbPais.AutoCompleteSource = AutoCompleteSource.CustomSource;
            cmbPais.AutoCompleteCustomSource = sugestoes;
            cmbPais.SelectedIndex = -1;
            cmbPais.Text = limparTexto ? string.Empty : textoAtual;
            cmbPais.DropDownStyle = ComboBoxStyle.DropDown;
        }

        private int? ObterPaisSelecionadoOuDigitado()
        {
            string texto = (cmbPais?.Text ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(texto))
            {
                return null;
            }

            int paisId = _trackRepo.GetOrInsertPais(texto);

            // The in-memory source is refreshed after persistence, never per keystroke.
            CarregarPaises(false);
            return paisId;
        }

        private void cmbPais_TextUpdate(object sender, EventArgs e)
        {
            if (_aplicandoAutocomplete)
            {
                return;
            }

            string textoDigitado = cmbPais.Text;
            Pais sugestao = EncontrarPaisPorPrefixo(textoDigitado);
            if (sugestao == null || sugestao.Nome.Length <= textoDigitado.Length ||
                string.Equals(sugestao.Nome, textoDigitado, StringComparison.Ordinal))
            {
                return;
            }

            _aplicandoAutocomplete = true;
            try
            {
                cmbPais.Text = sugestao.Nome;
                cmbPais.SelectionStart = textoDigitado.Length;
                cmbPais.SelectionLength = sugestao.Nome.Length - textoDigitado.Length;
                cmbPais.DroppedDown = true;
            }
            finally
            {
                _aplicandoAutocomplete = false;
            }
        }

        private Pais EncontrarPaisPorPrefixo(string texto)
        {
            string prefixo = NormalizarParaComparacao(texto);
            if (prefixo.Length == 0)
            {
                return null;
            }

            foreach (Pais pais in _paises)
            {
                if (NormalizarParaComparacao(pais.Nome).StartsWith(prefixo, StringComparison.OrdinalIgnoreCase))
                {
                    return pais;
                }
            }

            return null;
        }

        private static int CompararPaisesParaSugestao(Pais primeiro, Pais segundo)
        {
            int comparacao = string.Compare(
                NormalizarParaComparacao(primeiro.Nome),
                NormalizarParaComparacao(segundo.Nome),
                StringComparison.OrdinalIgnoreCase);

            return comparacao != 0
                ? comparacao
                : string.Compare(primeiro.Nome, segundo.Nome, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizarParaComparacao(string texto)
        {
            string decomposto = (texto ?? string.Empty).Trim().Normalize(NormalizationForm.FormD);
            var resultado = new StringBuilder(decomposto.Length);

            foreach (char caractere in decomposto)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(caractere) != UnicodeCategory.NonSpacingMark)
                {
                    resultado.Append(caractere);
                }
            }

            return resultado.ToString().Normalize(NormalizationForm.FormC);
        }

        private async void btnSelectFolder_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(AppConfig.PastaBase) || !Directory.Exists(AppConfig.PastaBase))
            {
                MessageBox.Show("Pasta Base não configurada no INI.", "Erro");
                return;
            }

            using (var fbd = new FolderBrowserDialog())
            {
                // 1. TENTA CARREGAR O CAMINHO SALVO NO ÚLTIMO SCAN
                // Isso evita que o Windows abra na pasta "Documentos" padrão
                if (!string.IsNullOrEmpty(AppConfig.UltimaPastaScan) && Directory.Exists(AppConfig.UltimaPastaScan))
                {
                    fbd.SelectedPath = AppConfig.UltimaPastaScan;
                }

                if (fbd.ShowDialog() == DialogResult.OK)
                {
                    string pastaOrigem = fbd.SelectedPath;
                    string pastaBase = AppConfig.PastaBase;

                    // 2. SALVA O NÍVEL ANTERIOR (PASTA PAI)
                    // Se o usuário selecionou "D:\Downloads\Músicas\BandaX", 
                    // salvaremos "D:\Downloads\Músicas" para que no próximo scan ele volte para lá.
                    var dirPai = Directory.GetParent(pastaOrigem);
                    if (dirPai != null)
                    {
                        // Aqui chamamos o método do seu AppConfig que grava no INI
                        AppConfig.SalvarUltimaPastaScan(dirPai.FullName);
                    }

                    btnSelectFolder.Enabled = false;
                    btnOkClose.Enabled = false;

                    _trackRepo.GetOrCreatePlaylist("AEscolher");
                    int? paisId = ObterPaisSelecionadoOuDigitado();

                    txtLog.Clear();
                    progressBar1.Value = 0;

                    try
                    {
                        var progress = new Progress<int>(p => progressBar1.Value = p);
                        var log = new Progress<string>(msg => AppendLog(msg));

                        // Verifica se é importação (ou seja, NÃO está dentro da pasta base)
                        bool isImportacao = !IsSubfolder(pastaBase, pastaOrigem);

                        if (isImportacao)
                        {
                            AppendLog(">>> MODO IMPORTAÇÃO: Movimentando arquivos...");

                            // Executa a importação
                            await Task.Run(() => _scanner.ImportarEscanear(pastaOrigem, pastaBase, progress, log, paisId));

                            // --- LÓGICA DE LIMPEZA ---
                            // Como terminou o await, tentamos apagar a pasta de origem (BandaX) que agora deve estar vazia
                            TentarApagarPastaSeVazia(pastaOrigem);
                        }
                        else
                        {
                            AppendLog(">>> MODO ESCANEAMENTO: Atualizando banco local...");
                            await Task.Run(() => _scanner.ScanFolder(pastaOrigem, progress, log, paisId));
                        }

                        AppendLog("=== PROCESSO CONCLUÍDO ===");
                        AppendLog("Você pode revisar o log acima. Clique em OK para encerrar.");

                        btnOkClose.Enabled = true;
                    }
                    catch (Exception ex)
                    {
                        AppendLog($"ERRO FATAL: {ex.Message}");
                        btnSelectFolder.Enabled = true;
                        btnOkClose.Enabled = true;
                    }
                }
            }
        }

        private void TentarApagarPastaSeVazia(string caminho)
        {
            try
            {
                // Verifica se a pasta ainda existe
                if (!Directory.Exists(caminho)) return;

                // Verifica se sobraram arquivos (recursivamente)
                string[] arquivosRestantes = Directory.GetFiles(caminho, "*.*", SearchOption.AllDirectories);

                if (arquivosRestantes.Length == 0)
                {
                    // Tenta apagar a pasta e subpastas vazias
                    Directory.Delete(caminho, true);
                    AppendLog($"LIMPEZA: A pasta de origem estava vazia e foi removida: {caminho}");
                }
                else
                {
                    AppendLog($"LIMPEZA: A pasta não foi apagada pois ainda contém {arquivosRestantes.Length} arquivos.");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"AVISO: Não foi possível apagar a pasta vazia. Motivo: {ex.Message}");
            }
        }

        private bool IsSubfolder(string parentPath, string childPath)
        {
            var parentUri = new Uri(parentPath.EndsWith("\\") ? parentPath : parentPath + "\\");
            var childUri = new Uri(childPath.EndsWith("\\") ? childPath : childPath + "\\");
            return parentUri.IsBaseOf(childUri);
        }

        private void AppendLog(string msg)
        {
            if (txtLog.IsDisposed) return;
            // Invoke necessário caso venha de outra thread
            this.BeginInvoke(new Action(() => {
                txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {msg}{Environment.NewLine}");
                txtLog.SelectionStart = txtLog.Text.Length;
                txtLog.ScrollToCaret();
            }));
        }

        private void btnOkClose_Click_1(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.OK;
            this.Close();
        }
    }
}
