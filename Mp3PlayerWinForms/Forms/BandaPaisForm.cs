using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using XP3.Data;
using XP3.Models;

namespace XP3.Forms
{
    public partial class BandaPaisForm : Form
    {
        private readonly Band _banda;
        private readonly TrackRepository _trackRepo;
        private string _paisTextoAnterior;

        public BandaPaisForm(Band banda, TrackRepository trackRepo)
        {
            _banda = banda ?? throw new ArgumentNullException(nameof(banda));
            _trackRepo = trackRepo ?? throw new ArgumentNullException(nameof(trackRepo));

            InitializeComponent();

            lblBandaValor.Text = _banda.Name ?? string.Empty;
            CarregarPaises();
            cmbPais.SelectionChangeCommitted += cmbPais_SelectionChangeCommitted;

            var paisAtual = string.IsNullOrWhiteSpace(_banda.PaisNome) ? string.Empty : _banda.PaisNome.Trim();
            cmbPais.Text = paisAtual;
            _paisTextoAnterior = paisAtual;
        }

        private void CarregarPaises()
        {
            cmbPais.BeginUpdate();
            try
            {
                cmbPais.DataSource = null;
                cmbPais.Items.Clear();

                cmbPais.DisplayMember = nameof(Pais.Nome);
                cmbPais.ValueMember = nameof(Pais.Id);
                var paises = _trackRepo.GetAllPaises();
                paises.Add(new Pais { Id = -1, Nome = "+ Novo pa\u00eds..." });
                cmbPais.DataSource = paises;
                cmbPais.SelectedIndex = -1;
                cmbPais.Text = string.Empty;
            }
            finally
            {
                cmbPais.EndUpdate();
            }
        }

        private void cmbPais_SelectionChangeCommitted(object sender, EventArgs e)
        {
            var pais = cmbPais.SelectedItem as Pais;
            if (pais == null || pais.Id != -1)
            {
                if (pais != null)
                    _paisTextoAnterior = pais.Nome;
                return;
            }

            using (var form = new NovoPaisForm(this))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    cmbPais.SelectedIndex = -1;
                    cmbPais.Text = _paisTextoAnterior ?? string.Empty;
                    return;
                }

                cmbPais.SelectedIndex = -1;
                cmbPais.Text = form.NomePais;
                _paisTextoAnterior = form.NomePais;
            }
        }

        private void btnSalvar_Click(object sender, EventArgs e)
        {
            try
            {
                var texto = cmbPais.Text.Trim();

                if (string.IsNullOrWhiteSpace(texto))
                {
                    _trackRepo.UpdateBandPais(_banda.Id, null);
                }
                else
                {
                    int paisId = ObterPaisIdExistente(texto);
                    if (paisId <= 0)
                        paisId = _trackRepo.GetOrInsertPais(texto);

                    _trackRepo.UpdateBandPais(_banda.Id, paisId);
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Não foi possível salvar o país.\n" + ex.Message,
                    "País", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private int ObterPaisIdExistente(string nome)
        {
            string nomeNormalizado = NormalizarNome(nome);
            return _trackRepo.GetAllPaises()
                .FirstOrDefault(p => NormalizarNome(p.Nome) == nomeNormalizado)?.Id ?? 0;
        }

        private static string NormalizarNome(string nome)
        {
            if (string.IsNullOrWhiteSpace(nome))
                return string.Empty;

            string decomposicao = nome.Trim().Normalize(NormalizationForm.FormD);
            var resultado = new System.Text.StringBuilder(decomposicao.Length);
            foreach (char caractere in decomposicao)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(caractere) != UnicodeCategory.NonSpacingMark)
                    resultado.Append(char.ToUpperInvariant(caractere));
            }

            return resultado.ToString().Normalize(NormalizationForm.FormC);
        }

        private void btnCancelar_Click(object sender, EventArgs e)
        {
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }
}
