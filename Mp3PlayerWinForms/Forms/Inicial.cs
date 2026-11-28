using Mp3PlayerWinForms.Services;
using SQLitePCL;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using XP3.Controls;
using XP3.Data;
using XP3.Models;
using XP3.Services;

// C:\Users\Dayse\AppData\Roaming\npm\codex resume 019e8be2-36f4-7f10-9c92-210139878dfb

namespace XP3.Forms
{
    public partial class Inicial : Form
    {
        private sealed class ResultadoExportacaoMusicas
        {
            public int Copiados { get; set; }
            public int Ignorados { get; set; }
            public int Falhas { get; set; }
        }

        private sealed class PlaylistSidebarListBox : XP3.Controls.BigCheckedListBox
        {
            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (e.Index < 0 || e.Index >= Items.Count)
                    return;

                bool isChecked = ShowCheckboxes && GetItemChecked(e.Index);
                bool isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                bool isHighlighted = e.Index == HighlightIndex;
                string texto = GetItemText(Items[e.Index]);
                bool ehAEscolher = Items[e.Index] is Playlist && Inicial.EhPlaylistAEscolher(texto);

                Color corFundo = BackColor;
                if (isHighlighted)
                    corFundo = HighlightBackColor;
                if (isSelected)
                    corFundo = Color.FromArgb(65, 65, 65);

                using (SolidBrush fundo = new SolidBrush(corFundo))
                    e.Graphics.FillRectangle(fundo, e.Bounds);

                float xTexto = e.Bounds.X + 10;
                if (ShowCheckboxes)
                {
                    int margem = (e.Bounds.Height - CheckBoxSize) / 2;
                    Rectangle rectCheck = new Rectangle(e.Bounds.X + 10, e.Bounds.Y + margem, CheckBoxSize, CheckBoxSize);
                    using (Pen borda = new Pen(Color.Gray, 2))
                        e.Graphics.DrawRectangle(borda, rectCheck);

                    if (isChecked)
                    {
                        using (SolidBrush check = new SolidBrush(Color.LightGreen))
                            e.Graphics.FillRectangle(check, rectCheck.X + 4, rectCheck.Y + 4, CheckBoxSize - 8, CheckBoxSize - 8);
                    }

                    xTexto = rectCheck.Right + 15;
                }

                texto = Inicial.ObterTextoVisualPlaylist(texto);
                Color corTexto = isSelected ? Color.White : ForeColor;
                if (!isSelected && isHighlighted)
                    corTexto = HighlightForeColor;
                //if (!isSelected && ehAEscolher)
                //    corTexto = Color.Orange;

                Font fonte = e.Font;
                Font fonteDestaque = null;
                try
                {
                    if (ehAEscolher)
                    {
                        fonteDestaque = new Font(e.Font, e.Font.Style | FontStyle.Bold);
                        fonte = fonteDestaque;
                    }

                    using (SolidBrush textoBrush = new SolidBrush(corTexto))
                    {
                        float alturaTexto = e.Graphics.MeasureString(texto, fonte).Height;
                        float yTexto = e.Bounds.Y + (e.Bounds.Height - alturaTexto) / 2f;
                        e.Graphics.DrawString(texto, fonte, textoBrush, xTexto, yTexto);
                    }
                }
                finally
                {
                    if (fonteDestaque != null)
                        fonteDestaque.Dispose();
                }

                e.DrawFocusRectangle();
            }
        }

        private static bool EhPlaylistAEscolher(string nome)
        {
            return string.Equals((nome ?? string.Empty).Trim(), "AESCOLHER", StringComparison.OrdinalIgnoreCase);
        }

        private static string ObterTextoVisualPlaylist(string nome)
        {
            return EhPlaylistAEscolher(nome) ? "AESCOLHER" : nome ?? string.Empty;
        }

        //private bool _modoDesenvolvimento = false;

        private AudioPlayerService _player;
        private TrackRepository _trackRepo;
        private IniFileService _iniService;
        private GlobalHotkeyService _hotkeyService;
        private KeyPollingService _pollingService;
        private KeyMonitorService _keyMonitorService; // NOVO: ServiÃƒÂ§o para monitorar teclas de volume
        private VolumeControlService _volumeControlService; // NOVO: ServiÃƒÂ§o para controle de volume

        private ToolTip _toolTipConfiguracao;
        private ContextMenuStrip _menuPlaylistLateral;
        private ContextMenuStrip _menuBandasLateral;
        private ToolStripMenuItem _itemRenomearPlaylist;

        private int _currentPlaylistId = 1;
        private readonly ContextoReproducao _contextoEscolha =
            new ContextoReproducao(TipoContextoReproducao.Escolha);
        private readonly ContextoReproducao _contextoProgramacao =
            new ContextoReproducao(TipoContextoReproducao.Programacao);
        private readonly Dictionary<int, int> _tracksMarcadasParaRemoverEscolha = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _tracksMarcadasParaApagarEscolha = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _tracksMarcadasParaRemoverProgramacao = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _tracksMarcadasParaApagarProgramacao = new Dictionary<int, int>();
        private bool _modoEscolhaAtivo;
        private bool _aEscolherIniciadaNestaExecucao;
        private bool _navegacaoBidirecionalAEscolherAtiva;
        private int _playlistOrigemAEscolherId = -1;
        private int _playlistAEscolherParId = -1;
        private bool _trocaDeContextoEmAndamento;
        private int _ultimaPlaylistNormalId = -1;
        private int _playlistSaidaManualAEscolherId = -1;
        private int _proximaListaEscolhaPendenteId;
        private int _proximaListaProgramacaoPendenteId;
        private bool _restauracaoInicialJaTentada;
        private bool _restauracaoInicialEmAndamento;
        private bool _restauracaoInicialAplicada;
        private bool _restauracaoInicialProtecaoAtiva;
        private bool _startupPlaylistResolvido;
        private bool _bloquearScrollParaMusicaRestauradaNaAbertura;
        private bool _ignorarAutoScrollMusicaAtualNaPrimeiraAtivacao;
        private bool _emTelaCheia = false;
        //private bool _janelaAberta = false;
        private Track _musicaAnterior = null; // Guarda a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica que acabou de tocar
        private readonly Dictionary<int, int> _tracksMarcadasParaRemover = new Dictionary<int, int>();
        private readonly Dictionary<int, int> _tracksMarcadasParaApagar = new Dictionary<int, int>();
        private int? _trackFinalizadaNaturalmenteId;
        private bool _fimNaturalNaListaAEscolher;
        private bool _marcarMusicaAnteriorNaTroca;
        private bool _retornoAEscolherAposScanPendente;
        private int? _trackIdRetornoAEscolherAposScan;

        // Mantenha apenas UMA declaraÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o aqui.
        private SpectrumControl spectrum;
        private VisualizacaoCordasControl visualizacaoCordas;
        private VisualizacaoOsciloscopioControl visualizacaoOsciloscopio;
        private VisualizacaoOsciloscopioTriploControl visualizacaoOsciloscopioTriplo;
        private VisualizacaoAuroraControl visualizacaoAurora;
        private VisualizacaoMargaridasControl visualizacaoMargaridas;
        private VisualizacaoCristaisControl visualizacaoCristais;
        private VisualizacaoHomenzinhosControl visualizacaoHomenzinhos;
        private VisualizacaoDancarinosControl visualizacaoDancarinos;
        private VisualizacaoFuteboControl visualizacaoFutebo;
        private ContextMenuStrip _menuVisualizador;
        private ToolStripMenuItem _menuSpectrum;
        private ToolStripMenuItem _menuCordas;
        private ToolStripMenuItem _menuOsciloscopio;
        private ToolStripMenuItem _menuOsciloscopioTriplo;
        private ToolStripMenuItem _menuAurora;
        private ToolStripMenuItem _menuMargaridas;
        private ToolStripMenuItem _menuCristais;
        private ToolStripMenuItem _menuHomenzinhos;
        private ToolStripMenuItem _menuDancarinos;
        private ToolStripMenuItem _menuFutebo;
        private bool _visualizacaoCordasAtiva;
        private bool _visualizacaoOsciloscopioAtiva;
        private bool _visualizacaoOsciloscopioTriploAtiva;
        private bool _visualizacaoAuroraAtiva;
        private bool _visualizacaoMargaridasAtiva;
        private bool _visualizacaoCristaisAtiva;
        private bool _visualizacaoHomenzinhosAtiva;
        private bool _visualizacaoDancarinosAtiva;
        private bool _visualizacaoFuteboAtiva;
        private readonly object _margaridasFftLock = new object();
        private float[] _ultimoFftMargaridas;
        private bool _atualizacaoMargaridasAgendada;
        private bool _preferenciaVisualizacaoRestaurada;
        private string _ultimoModoRenderizacaoLogado;
        private string _ultimaAssinaturaLayoutSpectrum;
        private readonly HashSet<string> _visualizadoresCriadosLogados = new HashSet<string>(StringComparer.Ordinal);
        private bool _logCordasRecebido;
        private TextBox txtEditorGrid;

        private XP3.Visualizers.VisualizerBase _visualizerWindow;
        private bool _abrindoVisualizador;
        private VideoPlayerForm _videoPlayerWindow;
        private YouTubePlayerForm _youtubePlayerWindow;
        private bool _fechandoMidiaFullscreen;
        private bool _encerrandoAplicacaoPorSeguranca;
        private List<Track> _allTracks = new List<Track>();
        private int _versaoCargaGrid;
        private bool _corrigirVirtualSizeAgendada;
        private bool _virtualSizeDivergenciaLogada;
        private readonly HashSet<int> _tracksComPularAlteradoNaSessao = new HashSet<int>();
        private bool _listaAtualEhBanda = false;
        private bool _listaTemporariaPaisAtiva;
        private string _nomePaisListaTemporaria;

        private ModernSeekBar modernSeekBar1;
        private bool _mostrarTempoRestante = false;

        private Button btnApagarErro;
        private Track _trackComErroAtual; // Guarda qual mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica deu pau

        private Panel _pnlLateral;
        private XP3.Controls.BigCheckedListBox _clbPlaylistsLateral;
        private Button _btnCopiarLat;
        private Button _btnMoverLat;
        private Button _btnExcluirLat;
        private Track _trackEmEdicao;
        private Label _lblTituloLateral;
        private Panel _pnlBotoesLateral;
        private bool FazSpectrum = true;
        private bool CarregandoListas = false;

        private float _picoMaximoDaSessao = 1.0f;

        private const int COL_N = 0;
        private const int COL_MUSICA = 1;
        private const int COL_BANDA = 2;
        private const int COL_PULAR = 5;
        private const int COL_PAIS = 8;
        private const int COL_MAXVOL = 9;

        private const float FONTE_NORMAL_GRID = 9f;
        private const float FONTE_MAX_GRID = 18f;

        private const float FONTE_NORMAL_LATERAL = 14f; // JÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ comeÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§a grande (antes era 11 ou 12)
        private const float FONTE_MAX_LATERAL = 24f;    // Fica GIGANTE ao maximizar (antes era 20)

        private FormWindowState _estadoAnterior = FormWindowState.Normal;
        private bool _janelaOcultadaPelaAppBar = false;
        private bool _fullAbertoPelaAppBar = false;

        private const int HotkeyScrollLockId = 9001;
        private const int WmHotkey = 0x0312;

        // Etapa 7: clique no icone do XP3 na barra de tarefas (restaurar janela minimizada).
        private const int WmSyscommand = 0x0112;
        private const int ScRestore = 0xF120;
        private const uint VkScroll = 0x91;
        private bool _scrollLockRegistered;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private List<Type> _visualizerTypes = new List<Type>
        {
            typeof(XP3.Visualizers.VisualizerRadial),
            typeof(XP3.Visualizers.VisualizerCarrinhos),
            typeof(XP3.Visualizers.VisualizerRoblox),
            typeof(XP3.Visualizers.VisualizerSprunki),
            typeof(XP3.Visualizers.VisualizerCannabis),
            typeof(XP3.Visualizers.VisualizerHypnotic),
            typeof(XP3.Visualizers.VisualizerMinecraft),
            typeof(XP3.Visualizers.VisualizerXevious),
            typeof(XP3.Visualizers.VisualizerDoom),
            typeof(XP3.Visualizers.VisualizerFatalArena),
            typeof(XP3.Visualizers.VisualizerMontanhas),
            typeof(XP3.Visualizers.VisualizerLandscape),
            typeof(XP3.Visualizers.VisualizerCityscape),
            typeof(XP3.Visualizers.VisualizerFlores),
            typeof(XP3.Visualizers.VisualizerFloresta),
            typeof(XP3.Visualizers.VisualizerCogumelos),
            typeof(XP3.Visualizers.VisualizerEspaco)
        };
        private List<Type> _visualizerTypesAtivos = new List<Type>();

        private int _currentVisualizerIndex = 0;
        private List<Track> _tracks = new List<Track>();

        // VariÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡veis para desenhar as zonas de Auto-Cue na barra
        private double _trackTotalSeconds = 0;
        private double _trackCutIni = 0;
        private double _trackCutFim = 0;
        private ContextMenuStrip _menuMusica;
        private ToolStripMenuItem _itemDefinirPaisMusica;
        private ContextMenuStrip _menuCorteBarra;
        private ToolStripMenuItem _itemMarcarCorteBarra;
        private double _percentualCorteBarra;
        private readonly string _versaoPrograma = Application.ProductVersion;

        // --- VARIÃƒÆ’Ã†â€™Ãƒâ€šÃ‚ÂVEIS DE CONTROLE DE FLUXO (ESTILO VB6 MudarLista) ---

        // Armazena o ID da lista que deve entrar a seguir (0 = Nenhuma)
        private int _proximaListaPendenteId = 0;

        // Flag que indica se o painel lateral estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ em "Modo de Seleção Agendada"
        private bool _modoTrocaProgramadaAtivo = false;

        // Guarda o ID da lista que estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ tocando agora para podermos filtrÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡-la da visÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o
        private int _listaAtualId = 0;

        // Adicione estas linhas junto com as outras declaraÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes de 'private'
        private bool _modoEscolhendoProximaLista = false;
        private ProgrammingRepository _progRepo; // O motor de busca de listas
        private bool _modoTrocaBandaAtivo = false;
        private Track _trackEmTrocaDeBanda = null;
        private List<Band> _bandasEmSelecao = new List<Band>();
        private bool _modoMesclagemPlaylistsAtivo = false;
        private bool _painelLateralMostrandoBandas = false;
        private string _buscaIncrementalBandas = string.Empty;
        private DateTime _dataUltimaTeclaBuscaBandas = DateTime.MinValue;
        private const int TimeoutBuscaIncrementalBandasMs = 1200;
        private Band _bandaContextoLateral;
        private Playlist _playlistContextoLateral;
        private DateTime _ultimaTrocaRelogio = DateTime.MinValue;
        private DateTime _ultimaAtualizacaoProximaProgramacao = DateTime.MinValue;
        private Label _lblProximaProgramacao;
        private int _contadorAprovadasDia;
        private DateTime _contadorAprovadasDiaReferencia = DateTime.MinValue;
        private bool _statusAprovadasHojeVisivel;
        private readonly HashSet<int> _musicasNoCicloAvaliacaoAEscolher = new HashSet<int>();
        private readonly AEscolherRoundStore _roundStoreAEscolher = new AEscolherRoundStore();
        private AEscolherEvaluationState _roundStateAEscolher;
        private bool _roundStoreAEscolherDisponivel = true;
        private bool _roundStoreAEscolherCorrompido;
        private readonly HashSet<int> _musicasAvaliadasNoCicloAEscolher = new HashSet<int>();
        private readonly HashSet<int> _musicasAprovadasNoCicloAEscolher = new HashSet<int>();
        private readonly HashSet<string> _musicasEscutadasNoCicloAEscolher = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool _recomendacaoAEscolherSuspensaAposImportacao;
        private bool _cicloAvaliacaoPersistenciaDisponivel = true;
        private int _playlistIdAEscolherCiclo = -1;
        private Label _lblRecomendacaoImportarBanda;
        private Label _lblEscutadasCicloAEscolher;
        private Label _lblEscolhidasRodadaAEscolher;
        private Label _lblEstadoRodadaAEscolher;
        private Button _btnNovaSelecaoAEscolher;
        private bool _criandoRodadaAEscolher;
        private int _trackIdEmProgressoEscutada = -1;
        private long _geracaoEmProgressoEscutada = -1;
        private long _ultimaPosicaoEscutadaMs;
        private long _ultimoTickProgressoEscutada;
        private double _progressoEfetivoEscutadaMs;
        private int _ultimoTotalEscutadasExibido = -1;
        private bool? _ultimoIndicadorEscutadasVisivel;
        private const string VideoDialogFilter = "Videos suportados|*.mp4;*.m4v;*.webm;*.ogv;*.ogg|MP4|*.mp4;*.m4v|WebM|*.webm|Ogg Video|*.ogv;*.ogg|Todos os arquivos|*.*";
        private string _statusAutoCueAtual = string.Empty;
        private string _statusVolumeNormalizacao = string.Empty;
        private readonly Color _lblStatusCueForeColorPadrao = Color.GreenYellow;
        private Panel _pnlAvisoScanner;
        private Label _lblAvisoScanner;
        private Button _btnScannerAEscolherSim;
        private Button _btnScannerAEscolherNao;
        private System.Windows.Forms.Timer _timerAvisoScanner;
        private System.Windows.Forms.Timer _timerAvisoAEscolher30s;
        private Form _formAvisoAEscolher30s;
        private Label _lblAvisoAEscolher30s;
        private Button _btnAvisoAEscolherSim;
        private Button _btnAvisoAEscolherMais30;
        private int? _trackIdAvisoAEscolher30s;
        private long _geracaoAvisoAEscolher30s = -1;
        private int _trackIdElegibilidadeAviso30s = -1;
        private long _geracaoElegibilidadeAviso30s = -1;
        private bool _avisoPermitidoTrackAtual;
        private int _playlistIdVerificadaAvisoAEscolher = -1;
        private bool _playlistVerificadaEhAEscolherAviso;
        private long _ultimoTickAvisoAEscolher30s;
        private double _segundosEfetivosAvisoAEscolher30s;
        private long _proximoIdAvisoAEscolher30s;
        private int _trackIdContextoAvisoAEscolher30s = -1;
        private long _geracaoContextoAvisoAEscolher30s = -1;
        private int _trackIdSemRodadaEscutaLogado = -1;
        private long _geracaoSemRodadaEscutaLogada = -1;
        private ContextoJanelaAvisoAEscolher30s _contextoJanelaAvisoAEscolher30s;
        private MouseEventHandler _handlerMouseSimAviso30s;
        private MouseEventHandler _handlerMouseMais30Aviso30s;
        private bool _avisoAEscolher30sSuspenso;
        private bool _processandoSimAvisoAEscolher30s;
        private bool _processandoRespostaAvisoAEscolher30s;
        private NotifyIcon _trayIconXp3;
        private bool _contextoFechamentoCapturado;

        private sealed class ContextoJanelaAvisoAEscolher30s
        {
            public long AvisoId { get; set; }
            public int TrackId { get; set; }
            public long GeracaoReproducao { get; set; }
            public FormWindowState WindowStateAntes { get; set; }
        }

        private sealed class FormAvisoMouseOnly : Form
        {
            protected override bool ShowWithoutActivation => true;

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                    cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                    return cp;
                }
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                if ((keyData & Keys.Alt) == Keys.Alt
                    || key == Keys.Enter || key == Keys.Space || key == Keys.Escape || key == Keys.Tab)
                    return true;
                return base.ProcessCmdKey(ref msg, keyData);
            }

            protected override bool ProcessDialogKey(Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                if (key == Keys.Enter || key == Keys.Space || key == Keys.Escape || key == Keys.Tab)
                    return true;
                return base.ProcessDialogKey(keyData);
            }
        }

        public bool Minimizado = false;

        public Inicial()
        {
            LogService.InicializarDiagnostico();
            InitializeComponent();
            this.KeyPreview = true;
            InicializarTrayIconXp3();

            // Atalhos globais do formulÃƒÂ¡rio
            this.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.PageDown)
                {
                    if (WindowState == FormWindowState.Minimized)
                        Debug.WriteLine("[ATALHO] PageDown ignorado motivo=Minimizado");
                    else
                        PularMusicaAtualPorPageDown();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape && _modoTrocaBandaAtivo)
                {
                    CancelarTrocaBanda();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            // ConfiguraÃƒÂ§ÃƒÂ£o do editor rÃƒÂ¡pido na Grid
            txtEditorGrid = new TextBox { Visible = false, BorderStyle = BorderStyle.FixedSingle };
            txtEditorGrid.KeyDown += TxtEditorGrid_KeyDown;
            txtEditorGrid.LostFocus += (s, e) => { txtEditorGrid.Visible = false; };
            this.lvTracks.Controls.Add(txtEditorGrid);

            this.Height = 750;
            this.MinimumSize = new Size(1000, 650);

            ConstruirPainelLateral();
            ConfigurarMenuPlaylistLateral();
            ConfigurarMenuBandasLateral();
            ConfigurarIndicadorProximaProgramacao();
            this.Activated += Inicial_Activated;
            this.ResizeEnd += (s, e) => RegistrarDiagnosticoLayoutSpectrum("LayoutAtualizado");

            // Evento de seleÃƒÂ§ÃƒÂ£o na Grid para atualizar painel lateral
            lvTracks.SelectedIndexChanged += (s, e) =>
            {
                if (lvTracks.SelectedIndices.Count > 0)
                {
                    int index = lvTracks.SelectedIndices[0];
                    if (index >= 0 && index < _allTracks.Count)
                    {
                        AtualizarPainelLateral(_allTracks[index]);
                    }
                }
            };

            // --- CRIAÃƒâ€¡ÃƒÆ’O DO BOTÃƒÆ’O DE EQUALIZAÃƒâ€¡ÃƒÆ’O ---
            var btnConfiguracao = new Button();
            btnConfiguracao.BackColor = Color.FromArgb(60, 60, 60);
            btnConfiguracao.FlatStyle = FlatStyle.Flat;
            btnConfiguracao.ForeColor = Color.White;
            btnConfiguracao.Location = new Point(btnNext.Right + 10, 15);
            btnConfiguracao.Name = "btnConfiguracao";
            btnConfiguracao.Size = new Size(50, 30);
            btnConfiguracao.TabIndex = 8;
            btnConfiguracao.Text = "⚙";
            btnConfiguracao.UseVisualStyleBackColor = false;
            btnConfiguracao.Click += BtnConfiguracao_Click;
            pnlControls.Controls.Add(btnConfiguracao);
            _toolTipConfiguracao = new ToolTip();
            _toolTipConfiguracao.SetToolTip(btnConfiguracao, "Configurações");

            var btnEqualizacao = new Button();
            btnEqualizacao.BackColor = Color.FromArgb(60, 60, 60);
            btnEqualizacao.FlatStyle = FlatStyle.Flat;
            btnEqualizacao.ForeColor = Color.White;
            btnEqualizacao.Location = new Point(btnConfiguracao.Right + 10, 15);
            btnEqualizacao.Name = "btnEqualizacao";
            btnEqualizacao.Size = new Size(50, 30);
            btnEqualizacao.TabIndex = 8;
            btnEqualizacao.Text = "EQ";
            btnEqualizacao.UseVisualStyleBackColor = false;
            btnEqualizacao.Click += BtnEqualizacao_Click;
            pnlControls.Controls.Add(btnEqualizacao);

            var btnNormalizacao = new Button();
            btnNormalizacao.BackColor = Color.FromArgb(60, 60, 60);
            btnNormalizacao.FlatStyle = FlatStyle.Flat;
            btnNormalizacao.ForeColor = Color.White;
            btnNormalizacao.Location = new Point(btnEqualizacao.Right + 10, 15);
            btnNormalizacao.Name = "btnNormalizacao";
            btnNormalizacao.Size = new Size(60, 30);
            btnNormalizacao.TabIndex = 9;
            btnNormalizacao.Text = "NORM";
            btnNormalizacao.UseVisualStyleBackColor = false;
            btnNormalizacao.Click += BtnNormalizacao_Click;
            pnlControls.Controls.Add(btnNormalizacao);
            btnNormalizacao.BringToFront();

            InicializarAvisoScanner();
            InicializarAvisoAEscolher30s();
            AtualizarVisualModoEscolha();
            AjustarLayoutControlesInferiores();
            AtualizarVisibilidadeModoEscolha();
            System.Diagnostics.Debug.WriteLine(
                $"[NORM UI] criado parent={btnNormalizacao.Parent?.Name} left={btnNormalizacao.Left} top={btnNormalizacao.Top} visible={btnNormalizacao.Visible} enabled={btnNormalizacao.Enabled}");

            // --- CONFIGURAÃƒâ€¡ÃƒÆ’O DINÃƒâ€šMICA DA INTERFACE ---

            // 1. Barra de Progresso (Custom Control)
            if (modernSeekBar1 == null)
            {
                modernSeekBar1 = new ModernSeekBar();
                modernSeekBar1.ProgressColor = Color.Cyan;
                modernSeekBar1.TrackColor = Color.FromArgb(40, 40, 40);
                modernSeekBar1.Paint += ModernSeekBar1_Paint;
                modernSeekBar1.MouseDown += ModernSeekBar1_MouseDown;

                modernSeekBar1.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                pnlProgress.Controls.Add(modernSeekBar1);
                pnlProgress.Resize += PnlProgress_Resize;
                PosicionarBarraProgresso();
                modernSeekBar1.Visible = false;
            }

            // 2. Posicionamento do RelÃƒÂ³gio (lblTempoAtual vindo do Designer)
            if (lblTempoAtual != null && lblTrackCount != null)
            {
                // Garante que o Label estÃƒÂ¡ dentro do painel de cabeÃƒÂ§alho
                if (lblTempoAtual.Parent != pnlHeader)
                {
                    pnlHeader.Controls.Add(lblTempoAtual);
                }

                // Define a posiÃƒÂ§ÃƒÂ£o baseada no contador de mÃƒÂºsicas (Folga de 20px)
                lblTempoAtual.Location = new Point(lblTrackCount.Left - lblTempoAtual.Width - 20, lblTrackCount.Top);

                // Ajustes para garantir que o clique funcione 100%
                lblTempoAtual.BackColor = Color.FromArgb(35, 35, 38); // Mesma cor do pnlHeader
                lblTempoAtual.Cursor = Cursors.Hand;

                // Troca o evento Click pelo MouseDown (SoluÃƒÂ§ÃƒÂ£o para o bug de "clique fantasma")
                //lblTempoAtual.Click -= lblTempoAtual_Click;
                lblTempoAtual.MouseDown += LblTempoAtual_MouseDown;

                lblTempoAtual.BringToFront();
            }
            // ------------------------------------------------------

            CarregarConfiguracoes();
            Batteries.Init();

            SetupServices();
            EqualizacaoGeralStore.Carregar(_iniService);
            AtualizarVisualBotaoEqualizacao();
            CarregarEstadoNormalizacao();
            AtualizarVisualBotaoNormalizacao();

            this.FormClosing += (s, e) =>
            {
                CancelarAvisoAEscolher30s("FECHAMENTO");
                LogService.GravarInfo("Inicial.FormClosing", $"CloseReason={e.CloseReason}; Cancel={e.Cancel}");
            };
            this.FormClosed += (s, e) =>
            {
                _timerAvisoAEscolher30s?.Stop();
                _timerAvisoAEscolher30s?.Dispose();
                LogService.GravarInfo("Inicial.FormClosed", $"CloseReason={e.CloseReason}");
            };

            // Assinatura do evento de troca automÃƒÂ¡tica de playlist
            if (_player != null)
            {
                _player.SolicitarTrocaDePlaylist += Player_SolicitarTrocaDePlaylist;
            }

            ConfigurarEventosDeTela();
            ConfigurarBotaoApagar();

            // ConfiguraÃƒÂ§ÃƒÂ£o da Grid Virtual
            lvTracks.ColumnClick += LvTracks_ColumnClick;
            lvTracks.VirtualMode = true;
            SincronizarVirtualListSize("InicializacaoGrid");
            lvTracks.LabelEdit = false;
            lvTracks.RetrieveVirtualItem += lvTracks_RetrieveVirtualItem;

            // InicializaÃƒÂ§ÃƒÂ£o da ProgramaÃƒÂ§ÃƒÂ£o/Playlist
            chkToggleProg.Checked = _player.ProgramacaoAtiva;
            AtualizarVisualBotaoAuto();

            _trackRepo.ProcessarRenomeacoesPendentes();

            InicializarReproducaoInicial();

            AtualizarCaptionJanela();
            AtualizarIndicadorProximaProgramacao();
        }

        private void LblTempoAtual_MouseDown(object sender, MouseEventArgs e)
        {
            LogService.GravarInfo("CLOCK_DEBUG", "Entrou no MouseDown do Label.");

            if (e.Button != MouseButtons.Left)
            {
                LogService.GravarInfo("CLOCK_DEBUG", $"Clique ignorado: Botão {e.Button} detectado.");
                return;
            }

            double msDesdeUltimaTroca = (DateTime.Now - _ultimaTrocaRelogio).TotalMilliseconds;
            LogService.GravarInfo("CLOCK_DEBUG", $"Tempo desde a última troca: {msDesdeUltimaTroca}ms.");

            if (msDesdeUltimaTroca < 1000)
            {
                LogService.GravarInfo("CLOCK_DEBUG", "REJEITADO: Clique muito rápido (Debounce).");
                return;
            }

            // InversÃƒÂ£o
            bool estadoAnterior = _mostrarTempoRestante;
            _mostrarTempoRestante = !_mostrarTempoRestante;
            _ultimaTrocaRelogio = DateTime.Now;

            LogService.GravarInfo("CLOCK_DEBUG", $"SUCESSO: Invertendo de {estadoAnterior} para {_mostrarTempoRestante}.");

            // ForÃƒÂ§a o Timer a rodar para atualizar o visual
            TimerProgresso_Tick(null, null);
        }

        private void TxtEditorGrid_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;

                int index = (int)txtEditorGrid.Tag;
                string novoNome = txtEditorGrid.Text.Trim();
                var track = _allTracks[index];

                if (!string.IsNullOrEmpty(novoNome) && novoNome != track.Title)
                {
                    try
                    {
                        // 1. Coloca na fila de tarefas!
                        _trackRepo.AgendarRenomeacao(track.Id, novoNome);

                        // 2. Atualiza a memÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³ria para a Grid ficar bonita na hora
                        track.Title = novoNome;

                        txtEditorGrid.Visible = false;
                        lvTracks.Invalidate(); // Redesenha

                        lblStatus.Text = "Nome atualizado! (Arquivo físico será renomeado no próximo boot)";
                        lblStatus.ForeColor = Color.Yellow;
                    }
                    catch (Exception ex)
                    {
                        LogService.GravarErro("Agendar Renomeacao UI", ex);
                    }
                }
                else
                {
                    txtEditorGrid.Visible = false;
                }
            }
            else if (e.KeyCode == Keys.Escape)
            {
                txtEditorGrid.Visible = false;
            }
        }
        private void ModernSeekBar1_Paint(object sender, PaintEventArgs e)
        {
            // SÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³ desenha se tivermos uma mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica vÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡lida carregada
            if (_trackTotalSeconds <= 0) return;

            var bar = (ModernSeekBar)sender;
            int w = bar.Width;
            int h = bar.Height;

            // Cor Laranja/Dourada (Goldenrod) com um pouco de transparÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncia
            using (var brushDourado = new SolidBrush(Color.FromArgb(180, 218, 165, 32)))
            {
                // DESENHO DO INÃƒÆ’Ã†â€™Ãƒâ€šÃ‚ÂCIO (SilÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncio inicial)
                if (_trackCutIni > 0)
                {
                    float ratioIni = (float)(_trackCutIni / _trackTotalSeconds);
                    int widthIni = (int)(w * ratioIni);
                    e.Graphics.FillRectangle(brushDourado, 0, 0, widthIni, h);
                }

                // DESENHO DO FIM (SilÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncio final / PrÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³xima mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica)
                // O CutFim ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© o ponto onde a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica PARA. EntÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o a ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡rea dourada ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© do CutFim atÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© o Total.
                if (_trackCutFim > 0 && _trackCutFim < _trackTotalSeconds)
                {
                    float ratioFim = (float)(_trackCutFim / _trackTotalSeconds);
                    int xFim = (int)(w * ratioFim);
                    int widthFim = w - xFim;
                    e.Graphics.FillRectangle(brushDourado, xFim, 0, widthFim, h);
                }
            }
        }

        private void PnlProgress_Resize(object sender, EventArgs e)
        {
            PosicionarBarraProgresso();
        }

        private void PosicionarBarraProgresso()
        {
            if (modernSeekBar1 == null || pnlProgress == null)
                return;

            int altura = Math.Min(15, pnlProgress.ClientSize.Height);
            modernSeekBar1.Bounds = new Rectangle(
                12,
                Math.Max(0, (pnlProgress.ClientSize.Height - altura) / 2),
                Math.Max(0, pnlProgress.ClientSize.Width - 24),
                altura);
        }

        private void RegistrarDiagnosticoLayoutSpectrum(string evento)
        {
            Control visualizador = ObterVisualizadorAtivo();
            string assinatura = evento
                + "|" + (visualizador == null ? "null" : visualizador.GetType().Name + ":" + visualizador.Bounds + ":" + visualizador.Visible)
                + "|" + (modernSeekBar1 == null ? "null" : modernSeekBar1.Bounds.ToString());
            if (string.Equals(_ultimaAssinaturaLayoutSpectrum, assinatura, StringComparison.Ordinal))
                return;
            _ultimaAssinaturaLayoutSpectrum = assinatura;

            LogService.GravarEventoDiagnostico("[SPECTRUM-LAYOUT] Evento=" + evento
                + " Visualizador=" + ObterNomeVisualizador(visualizador)
                + " Parent=" + (visualizador?.Parent == null ? "null" : visualizador.Parent.Name)
                + " Visible=" + (visualizador != null && visualizador.Visible)
                + " Bounds=" + (visualizador == null ? Rectangle.Empty.ToString() : visualizador.Bounds.ToString())
                + " ClientRectangle=" + (visualizador?.Parent == null ? Rectangle.Empty.ToString() : visualizador.Parent.ClientRectangle.ToString())
                + " Dock=" + (visualizador == null ? DockStyle.None.ToString() : visualizador.Dock.ToString())
                + " Anchor=" + (visualizador == null ? AnchorStyles.None.ToString() : visualizador.Anchor.ToString())
                + " ParentLayout=" + Name
                + " PnlControlsBounds=" + pnlControls.Bounds
                + " BarraParent=" + (modernSeekBar1?.Parent == null ? "null" : modernSeekBar1.Parent.Name)
                + " BarraVisible=" + (modernSeekBar1 != null && modernSeekBar1.Visible)
                + " BarraBounds=" + (modernSeekBar1 == null ? Rectangle.Empty.ToString() : modernSeekBar1.Bounds.ToString())
                + " SpectrumHostBounds=" + pnlSpectrumHost.Bounds);

            if (visualizador != null && visualizador.Parent == pnlSpectrumHost
                && !pnlSpectrumHost.ClientRectangle.Contains(visualizador.Bounds))
            {
                LogService.GravarEventoDiagnostico("[SPECTRUM-LAYOUT] Evento=ControleForaDaArea Controle="
                    + ObterNomeVisualizador(visualizador) + " Parent=" + pnlSpectrumHost.Name
                    + " Bounds=" + visualizador.Bounds + " ClientRectangle=" + pnlSpectrumHost.ClientRectangle);
            }

            if (modernSeekBar1 != null && modernSeekBar1.Parent == pnlProgress
                && !pnlProgress.ClientRectangle.Contains(modernSeekBar1.Bounds))
            {
                LogService.GravarEventoDiagnostico("[SPECTRUM-LAYOUT] Evento=ControleForaDaArea Controle=ModernSeekBar Parent="
                    + pnlProgress.Name + " Bounds=" + modernSeekBar1.Bounds
                    + " ClientRectangle=" + pnlProgress.ClientRectangle);
            }
        }

        private void ConfigurarMenuCorteBarra()
        {
            _menuCorteBarra = new ContextMenuStrip();
            _itemMarcarCorteBarra = new ToolStripMenuItem();
            _itemMarcarCorteBarra.Click += (s, e) => MarcarCorteNaPosicaoDaBarra();
            _menuCorteBarra.Items.Add(_itemMarcarCorteBarra);
        }

        private void ConfigurarMenuMusica()
        {
            _menuMusica = new ContextMenuStrip();

            var itemTocarMenos = new ToolStripMenuItem("Tocar menos");
            var itemMudarBanda = new ToolStripMenuItem("Mudar de banda");
            var itemVideo = new ToolStripMenuItem("Video");
            var itemYouTube = new ToolStripMenuItem("YouTube");
            var itemEqualizacao = new ToolStripMenuItem("Equalização");
            var itemHistorico = new ToolStripMenuItem("Histórico");
            _itemDefinirPaisMusica = new ToolStripMenuItem("Definir país");
            var itemRetirarDepoisDeTocar = new ToolStripMenuItem("Retirar da lista depois de tocar");
            var itemApagarDepoisDeTocar = new ToolStripMenuItem("Apagar a lista depois de tocar");
            var itemAbrirPasta = new ToolStripMenuItem("Abrir pasta da musica");
            var itemCopiarCaminho = new ToolStripMenuItem("Copiar Caminho");
            var itemRenomear = new ToolStripMenuItem("Renomear musica");
            var itemOuvirPais = new ToolStripMenuItem("OUVIR MÚSICAS DE UM PAÍS...");
            var itemCopiarRelacao = new ToolStripMenuItem("COPIAR RELAÇÃO DE MÚSICAS");
            var itemExportarMusicas = new ToolStripMenuItem("COPIAR MÚSICAS PARA UMA PASTA...");

            _menuMusica.Items.Add(itemTocarMenos);
            _menuMusica.Items.Add(itemMudarBanda);
            _menuMusica.Items.Add(itemVideo);
            _menuMusica.Items.Add(itemYouTube);
            _menuMusica.Items.Add(itemEqualizacao);
            _menuMusica.Items.Add(itemHistorico);
            _menuMusica.Items.Add(_itemDefinirPaisMusica);
            _menuMusica.Items.Add(itemRetirarDepoisDeTocar);
            _menuMusica.Items.Add(itemApagarDepoisDeTocar);
            _menuMusica.Items.Add(new ToolStripSeparator());
            _menuMusica.Items.Add(itemAbrirPasta);
            _menuMusica.Items.Add(itemCopiarCaminho);
            _menuMusica.Items.Add(itemRenomear);
            _menuMusica.Items.Add(new ToolStripSeparator());
            _menuMusica.Items.Add(itemOuvirPais);
            _menuMusica.Items.Add(itemCopiarRelacao);
            _menuMusica.Items.Add(itemExportarMusicas);

            itemTocarMenos.Click += (s, e) => TocaMenos();
            itemMudarBanda.Click += (s, e) => MudarBanda();
            itemVideo.Click += (s, e) => VincularVideoMusica();
            itemYouTube.Click += (s, e) => EditarUrlYouTubeMusica();
            itemEqualizacao.Click += (s, e) => AbrirEqualizacaoMusica();
            itemHistorico.Click += (s, e) => MostrarHistoricoMusica(ObterTrackSelecionada());
            _itemDefinirPaisMusica.Click += (s, e) => DefinirPaisDaMusicaSelecionada();
            itemRetirarDepoisDeTocar.Click += (s, e) => AlternarRetiradaDepoisDeTocar();
            itemApagarDepoisDeTocar.Click += (s, e) => AlternarApagarDepoisDeTocar();
            itemAbrirPasta.Click += (s, e) => AbrirPasta();
            itemCopiarCaminho.Click += (s, e) => CopiarCaminhoMusicaSelecionada();
            itemRenomear.Click += (s, e) => Renomear();
            itemOuvirPais.Click += (s, e) => AbrirSelecaoPaisParaReproducao();
            itemCopiarRelacao.Click += (s, e) => CopiarRelacaoMusicasGrid();
            itemExportarMusicas.Click += async (s, e) => await CopiarMusicasGridParaPastaAsync();

            _menuMusica.Opening += (s, e) =>
            {
                var trackSelecionada = ObterTrackSelecionada();
                if (trackSelecionada != null)
                    Debug.WriteLine($"[HISTORICO] Menu exibido Musica={trackSelecionada.Id}");
                if (trackSelecionada == null)
                {
                    e.Cancel = true;
                    return;
                }

                itemRetirarDepoisDeTocar.Checked = EstaMarcadaParaRetirarDepoisDeTocar(trackSelecionada);
                itemApagarDepoisDeTocar.Checked = EstaMarcadaParaApagarDepoisDeTocar(trackSelecionada);
                _itemDefinirPaisMusica.Enabled = trackSelecionada != null && trackSelecionada.BandId > 0;
                bool temListaGrid = ObterMusicasGridVisiveis().Count > 0;
                itemCopiarRelacao.Enabled = temListaGrid;
                itemExportarMusicas.Enabled = temListaGrid;
                itemOuvirPais.Enabled = _trackRepo != null;
            };

            lvTracks.ContextMenuStrip = _menuMusica;
            lvTracks.MouseDown += LvTracks_MouseDownMenuMusica;
        }

        private void MostrarHistoricoMusica(Track track)
        {
            if (track == null || _trackRepo == null) return;

            Debug.WriteLine($"[HIST/POPUP] trackId={track.Id} consulta=10");
            var reproducoes = _trackRepo.ObterHistoricoMusicaIniciada(track.Id, 10);
            var conclusoes = _trackRepo.ObterHistoricoMusicaTocada(track.Id, 10);
            Debug.WriteLine($"[HIST/POPUP] trackId={track.Id} reproducoes={(reproducoes == null ? 0 : reproducoes.Count)} conclusoes={(conclusoes == null ? 0 : conclusoes.Count)}");

            var linhasReproducoes = new List<string>();
            foreach (var item in reproducoes)
            {
                string data;
                if (item.DataHora != DateTime.MinValue)
                {
                    data = item.DataHora.ToString("dd/MM/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
                }
                else
                {
                    data = item.DataHoraTexto ?? string.Empty;
                }

                string lista = string.IsNullOrWhiteSpace(item.ListaNome)
                    ? "(lista não registrada)"
                    : item.ListaNome;
                string origem = string.IsNullOrWhiteSpace(item.Origem) ? string.Empty : " [" + item.Origem + "]";
                linhasReproducoes.Add(data + " - " + lista + origem);
            }

            var linhasConclusoes = new List<string>();
            foreach (var item in conclusoes)
            {
                string data = item.DataHora != DateTime.MinValue
                    ? item.DataHora.ToString("dd/MM/yyyy HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)
                    : item.DataHoraTexto ?? string.Empty;
                string lista = string.IsNullOrWhiteSpace(item.ListaNome)
                    ? "(lista nao registrada)"
                    : item.ListaNome;
                linhasConclusoes.Add(data + " - " + lista);
            }

            string textoReproducoes = linhasReproducoes.Count == 0
                ? "Nenhuma reproducao registrada."
                : string.Join(Environment.NewLine, linhasReproducoes);
            string textoConclusoes = linhasConclusoes.Count == 0
                ? "Nenhuma conclusao registrada."
                : string.Join(Environment.NewLine, linhasConclusoes);

            MessageBox.Show(this,
                "REPRODUCOES\r\n-----------\r\n" + textoReproducoes + "\r\n\r\nCONCLUSOES\r\n----------\r\n" + textoConclusoes,
                "Historico de reproducao - " + track.Title,
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        private void MudarBanda()
        {
            var track = ObterTrackSelecionada();
            if (track == null) return;

            _trackEmTrocaDeBanda = track;
            _modoTrocaBandaAtivo = true;
            _bandasEmSelecao = _trackRepo.GetAllBands();

            _clbPlaylistsLateral.Items.Clear();
            _clbPlaylistsLateral.ShowCheckboxes = false;
            _clbPlaylistsLateral.DisplayMember = "Name";
            _clbPlaylistsLateral.BackColor = Color.FromArgb(55, 45, 25);
            _clbPlaylistsLateral.HighlightIndex = -1;

            _clbPlaylistsLateral.Items.Add(new Band { Id = 0, Name = "+ Nova banda" });
            foreach (var banda in _bandasEmSelecao)
            {
                _clbPlaylistsLateral.Items.Add(banda);
            }

            _lblTituloLateral.Text = "Escolha a nova banda";
            _lblTituloLateral.BackColor = Color.FromArgb(80, 60, 20);
            _lblTituloLateral.ForeColor = Color.Gold;

            if (_pnlBotoesLateral != null)
            {
                _pnlBotoesLateral.Visible = false;
            }

            lblStatus.Text = $"Mudar banda: {track.Title}. Escolha uma banda na lista lateral ou ESC para cancelar.";
            lblStatus.ForeColor = Color.Gold;
        }

        private void VincularVideoMusica()
        {
            var track = ObterTrackSelecionada();
            if (track == null) return;

            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Selecionar video da musica";
                dialog.Filter = VideoDialogFilter;
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;

                string videoAtual = _trackRepo.GetTrackVideoPath(track.Id);
                if (!string.IsNullOrWhiteSpace(videoAtual) && File.Exists(videoAtual))
                {
                    dialog.InitialDirectory = Path.GetDirectoryName(videoAtual);
                    dialog.FileName = Path.GetFileName(videoAtual);
                }

                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                _trackRepo.UpdateTrackVideoPath(track.Id, dialog.FileName);
                track.VideoPath = dialog.FileName;

                if (_player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id)
                {
                    _player.CurrentTrack.VideoPath = dialog.FileName;
                    AtualizarMidiaFullscreen(track.Id);
                }

                lblStatus.Text = $"Video vinculado: {track.Title}";
                lblStatus.ForeColor = Color.LightGreen;
            }
        }

        private void EditarUrlYouTubeMusica()
        {
            var track = ObterTrackSelecionada();
            if (track == null) return;

            string atual = _trackRepo.GetTrackYouTubeUrl(track.Id) ?? string.Empty;
            string novaUrl = ShowInputBox("YouTube", "URL do YouTube:", atual);
            if (novaUrl == null) return;

            _trackRepo.UpdateTrackYouTubeUrl(track.Id, novaUrl);

            if (_player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id)
            {
                AtualizarMidiaFullscreen(track.Id);
            }

            lblStatus.Text = string.IsNullOrWhiteSpace(novaUrl)
                ? $"YouTube removido: {track.Title}"
                : $"YouTube atualizado: {track.Title}";
            lblStatus.ForeColor = Color.LightGreen;
        }

        private void AbrirEqualizacaoMusica()
        {
            var track = ObterTrackSelecionada();
            if (track == null) return;

            using (var form = new FrmEqualizacaoMusica(
                track,
                _trackRepo,
                (bandas, ativa) =>
                {
                    if (_player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id)
                    {
                        _player.PreviewEqualizerBands(bandas, ativa);
                    }
                },
                () =>
                {
                    if (_player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id)
                    {
                        _player.RestaurarEqualizacaoDaTrackAtual();
                    }
                }))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    if (_player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id)
                    {
                        _player.CurrentTrack.EqualizacaoPresetId = track.EqualizacaoPresetId;
                        _player.CurrentTrack.EqualizacaoBandas = track.EqualizacaoBandas;
                        _player.CurrentTrack.EqualizacaoAtiva = track.EqualizacaoAtiva;
                        _player.AplicarEqualizacaoDaTrack(track);
                    }

                    lvTracks.Refresh();
                    lblStatus.Text = $"Equalizacao atualizada: {track.Title}";
                    lblStatus.ForeColor = Color.LightGreen;
                }
            }
        }

        private void LvTracks_MouseDownMenuMusica(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right)
            {
                return;
            }

            var item = lvTracks.GetItemAt(e.X, e.Y);
            if (item == null)
            {
                lvTracks.ContextMenuStrip = null;
                return;
            }

            lvTracks.SelectedIndices.Clear();
            item.Selected = true;
            lvTracks.FocusedItem = item;
            lvTracks.ContextMenuStrip = _menuMusica;
        }

        private void AbrirSelecaoPaisParaReproducao()
        {
            List<Pais> paises;
            try
            {
                paises = _trackRepo?.GetAllPaises() ?? new List<Pais>();
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=Falha Operacao=CARREGAR_PAISES Motivo={ex.GetType().Name}:{ex.Message}");
                MessageBox.Show(this, "Não foi possível carregar os países cadastrados.", "Ouvir por país", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            using (var form = new Form())
            using (var combo = new ComboBox())
            using (var label = new Label())
            using (var ouvir = new Button())
            using (var cancelar = new Button())
            {
                LogService.GravarEventoDiagnostico("[PAIS-LISTA] Evento=JanelaPaisAberta");
                form.Text = "Ouvir músicas de um país";
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.MinimizeBox = false;
                form.MaximizeBox = false;
                form.ShowInTaskbar = false;
                form.ClientSize = new Size(360, 112);

                label.Text = "Selecione o país:";
                label.AutoSize = true;
                label.Location = new Point(14, 14);

                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.DisplayMember = "Nome";
                combo.ValueMember = "Id";
                combo.DataSource = paises.OrderBy(pais => pais.Nome, StringComparer.CurrentCultureIgnoreCase).ToList();
                combo.Location = new Point(14, 38);
                combo.Size = new Size(332, 24);

                ouvir.Text = "OUVIR";
                ouvir.DialogResult = DialogResult.OK;
                ouvir.Location = new Point(166, 76);
                ouvir.Size = new Size(86, 26);
                ouvir.Enabled = paises.Count > 0;

                cancelar.Text = "CANCELAR";
                cancelar.DialogResult = DialogResult.Cancel;
                cancelar.Location = new Point(260, 76);
                cancelar.Size = new Size(86, 26);

                form.Controls.Add(label);
                form.Controls.Add(combo);
                form.Controls.Add(ouvir);
                form.Controls.Add(cancelar);
                form.AcceptButton = ouvir;
                form.CancelButton = cancelar;

                if (form.ShowDialog(this) != DialogResult.OK || !(combo.SelectedItem is Pais paisSelecionado))
                    return;

                try
                {
                    var tracks = _trackRepo.GetTracksByPaisId(paisSelecionado.Id)
                        .Where(track => track != null
                            && !string.IsNullOrWhiteSpace(track.FilePath)
                            && File.Exists(track.FilePath)
                            && ArquivoEhValido(track.FilePath))
                        .GroupBy(track => track.Id)
                        .Select(group => group.First())
                        .OrderBy(track => track.BandName, StringComparer.CurrentCultureIgnoreCase)
                        .ThenBy(track => track.Title, StringComparer.CurrentCultureIgnoreCase)
                        .ToList();

                    LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=PaisSelecionado PaisId={paisSelecionado.Id} Total={tracks.Count}");
                    if (tracks.Count == 0)
                    {
                        lblStatus.Text = "Não há músicas reproduzíveis cadastradas para " + paisSelecionado.Nome + ".";
                        lblStatus.ForeColor = Color.Gold;
                        return;
                    }

                    IniciarListaTemporariaPais(paisSelecionado, tracks);
                }
                catch (Exception ex)
                {
                    LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=Falha Operacao=CONSULTAR_PAIS PaisId={paisSelecionado.Id} Motivo={ex.GetType().Name}:{ex.Message}");
                    MessageBox.Show(this, "Não foi possível montar a lista do país selecionado.", "Ouvir por país", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void IniciarListaTemporariaPais(Pais pais, List<Track> tracks)
        {
            if (pais == null || tracks == null || tracks.Count == 0 || _player == null)
                return;

            CancelarAvisoAEscolher30s("TROCA_CONTEXTO_PAIS");

            _listaTemporariaPaisAtiva = true;
            _nomePaisListaTemporaria = pais.Nome;
            _listaAtualEhBanda = true;
            _allTracks = tracks;
            _musicaAnterior = null;
            _trackFinalizadaNaturalmenteId = null;
            _fimNaturalNaListaAEscolher = false;
            _marcarMusicaAnteriorNaTroca = false;
            _player.TemporaryPlaybackContext = true;
            _player.RepeatPlaylistAtEnd = false;
            _player.AplicarRegraPularPulado = false;
            _player.SetPlaylist(_allTracks);

            lblPlaylistTitle.Text = "País: " + pais.Nome;
            lblTrackCount.Text = _allTracks.Count + " músicas";
            ConfigurarColunasGrid();
            SincronizarVirtualListSize("ListaTemporariaPais");
            if (lvTracks != null)
            {
                lvTracks.SelectedIndices.Clear();
                lvTracks.Invalidate();
            }

            LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=ListaTemporariaCriada PaisId={pais.Id} Total={_allTracks.Count}");
            bool iniciou = false;
            for (int index = 0; index < _allTracks.Count && !iniciou; index++)
            {
                _player.PlayAutomatico(index, true);
                iniciou = _player.IsPlaying;
            }

            if (!iniciou)
            {
                lblStatus.Text = "Nenhuma música do país pôde ser iniciada.";
                lblStatus.ForeColor = Color.Gold;
                LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=Falha Operacao=INICIAR_REPRODUCAO PaisId={pais.Id} Motivo=NenhumaFaixaIniciada");
                return;
            }

            LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=ReproducaoIniciada PaisId={pais.Id} TrackId={_player.CurrentPlaybackTrackId}");
        }

        private void EncerrarListaTemporariaPais(string motivo)
        {
            if (!_listaTemporariaPaisAtiva)
                return;

            LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=ListaTemporariaEncerrada Motivo={motivo}");
            _listaTemporariaPaisAtiva = false;
            _nomePaisListaTemporaria = null;
            _musicaAnterior = null;
            _trackFinalizadaNaturalmenteId = null;
            _fimNaturalNaListaAEscolher = false;
            _marcarMusicaAnteriorNaTroca = false;
            if (_player != null)
            {
                _player.TemporaryPlaybackContext = false;
                _player.RepeatPlaylistAtEnd = true;
            }
        }

        private void DefinirPaisDaMusicaSelecionada()
        {
            var track = ObterTrackSelecionada();
            if (track == null || track.BandId <= 0)
            {
                return;
            }

            var banda = _trackRepo.GetBandById(track.BandId) ?? new Band
            {
                Id = track.BandId,
                Name = track.BandName,
                PaisId = track.PaisId,
                PaisNome = track.PaisNome
            };

            using (var form = new BandaPaisForm(banda, _trackRepo))
            {
                if (form.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }
            }

            var bandaAtualizada = _trackRepo.GetBandById(track.BandId);
            if (bandaAtualizada == null)
            {
                return;
            }

            foreach (var musica in _allTracks.Where(t => t.BandId == bandaAtualizada.Id))
            {
                musica.PaisId = bandaAtualizada.PaisId;
                musica.PaisNome = bandaAtualizada.PaisNome;
            }

            if (track.BandId == bandaAtualizada.Id)
            {
                track.PaisId = bandaAtualizada.PaisId;
                track.PaisNome = bandaAtualizada.PaisNome;
            }

            lvTracks.Invalidate();
            lvTracks.Refresh();
        }

        private void ConfigurarIndicadorProximaProgramacao()
        {
            pnlHeader.Height = 64;
            lblPlaylistTitle.Location = new Point(lblPlaylistTitle.Left, 6);
            lblTempoAtual.Location = new Point(lblTempoAtual.Left, 8);
            lblTrackCount.Location = new Point(lblTrackCount.Left, 8);

            _lblProximaProgramacao = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Color.Gold,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Location = new Point(lblPlaylistTitle.Left, 35),
                Size = new Size(520, 20),
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = false
            };

            pnlHeader.Controls.Add(_lblProximaProgramacao);
            _lblProximaProgramacao.BringToFront();
            lblPlaylistTitle.BringToFront();

            _lblRecomendacaoImportarBanda = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Color.Orange,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Location = new Point(lblPlaylistTitle.Left, 57),
                Size = new Size(400, 20),
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "Recomendo importar mais uma banda",
                Visible = false
            };
            pnlHeader.Controls.Add(_lblRecomendacaoImportarBanda);
            _lblRecomendacaoImportarBanda.BringToFront();

            _lblEscutadasCicloAEscolher = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Color.LightSkyBlue,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Size = new Size(145, 20),
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = false
            };
            pnlHeader.Controls.Add(_lblEscutadasCicloAEscolher);

            _lblEscolhidasRodadaAEscolher = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Color.LightGreen,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Size = new Size(110, 20),
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = false
            };
            pnlHeader.Controls.Add(_lblEscolhidasRodadaAEscolher);

            _lblEstadoRodadaAEscolher = new Label
            {
                AutoSize = false,
                BackColor = Color.Transparent,
                ForeColor = Color.Silver,
                Font = new Font("Segoe UI", 8F, FontStyle.Italic),
                Location = new Point(lblPlaylistTitle.Left, 57),
                Size = new Size(245, 20),
                TextAlign = ContentAlignment.MiddleLeft,
                Visible = false
            };
            pnlHeader.Controls.Add(_lblEstadoRodadaAEscolher);

            _btnNovaSelecaoAEscolher = new Button
            {
                Text = "NOVA SELEÇÃO",
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(55, 65, 55),
                ForeColor = Color.WhiteSmoke,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Size = new Size(112, 24),
                Visible = false
            };
            _btnNovaSelecaoAEscolher.FlatAppearance.BorderColor = Color.FromArgb(100, 130, 100);
            _btnNovaSelecaoAEscolher.Click += BtnNovaSelecaoAEscolher_Click;
            pnlHeader.Controls.Add(_btnNovaSelecaoAEscolher);
            AtualizarLayoutIndicadoresAvaliacaoAEscolher();
        }

        private void AtualizarLayoutIndicadoresAvaliacaoAEscolher()
        {
            if (pnlHeader == null || pnlHeader.IsDisposed || _lblEscutadasCicloAEscolher == null)
                return;

            int largura = pnlHeader.ClientSize.Width;
            _lblEscutadasCicloAEscolher.Location = new Point(Math.Max(0, largura - 275), 35);
            if (_lblEscolhidasRodadaAEscolher != null)
                _lblEscolhidasRodadaAEscolher.Location = new Point(Math.Max(0, largura - 390), 35);
            if (_btnNovaSelecaoAEscolher != null)
                _btnNovaSelecaoAEscolher.Location = new Point(Math.Max(0, largura - 125), 57);

            if (_lblProximaProgramacao != null && !_lblProximaProgramacao.IsDisposed)
                _lblProximaProgramacao.Size = new Size(Math.Max(80, _lblEscolhidasRodadaAEscolher.Left - _lblProximaProgramacao.Left - 8), 20);

            if (_lblEstadoRodadaAEscolher != null && !_lblEstadoRodadaAEscolher.IsDisposed)
            {
                bool semRodadaOuErro = _roundStoreAEscolherCorrompido || ObterRodadaAtivaAEscolher() == null;
                int left = lblPlaylistTitle.Left;
                int right = _btnNovaSelecaoAEscolher?.Left ?? largura;
                if (semRodadaOuErro)
                    _lblEstadoRodadaAEscolher.Location = new Point(left, 57);
                else
                    _lblEstadoRodadaAEscolher.Location = new Point(Math.Max(left + 360, right - 245), 57);
                _lblEstadoRodadaAEscolher.Size = new Size(Math.Max(80, right - _lblEstadoRodadaAEscolher.Left - 8), 20);
                _lblEstadoRodadaAEscolher.AutoEllipsis = false;
            }
        }

        private void AtualizarIndicadoresAvaliacaoAEscolher(bool registrarMudancaVisual)
        {
            if (IsDisposed || Disposing || _lblEscutadasCicloAEscolher == null || _lblEscutadasCicloAEscolher.IsDisposed)
                return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => AtualizarIndicadoresAvaliacaoAEscolher(registrarMudancaVisual)));
                return;
            }

            AtualizarLayoutIndicadoresAvaliacaoAEscolher();
            bool emAEscolher = ListaVisualAtualEhAEscolher();
            bool tocandoAEscolher = emAEscolher && _player != null && _player.IsPlaying
                && _player.CurrentPlaybackTrackId.HasValue;
            var rodada = ObterRodadaAtivaAEscolher();
            int totalEscutadas = rodada?.Participants.Count(participante => participante.Listened) ?? 0;
            int totalEscolhidas = rodada?.Participants.Count(participante => participante.Approved) ?? 0;
            bool mostrarEscutadas = tocandoAEscolher && totalEscutadas > 0;
            _lblEscutadasCicloAEscolher.Text = "Escutadas: " + totalEscutadas;
            _lblEscutadasCicloAEscolher.Visible = mostrarEscutadas;
            _lblEscolhidasRodadaAEscolher.Text = "Escolhidas: " + totalEscolhidas;
            _lblEscolhidasRodadaAEscolher.Visible = emAEscolher && rodada != null && totalEscolhidas > 0;
            _btnNovaSelecaoAEscolher.Visible = emAEscolher && !_roundStoreAEscolherCorrompido;
            _btnNovaSelecaoAEscolher.Enabled = _roundStoreAEscolherDisponivel && !_criandoRodadaAEscolher;
            _lblEstadoRodadaAEscolher.Visible = emAEscolher
                && !(_lblRecomendacaoImportarBanda?.Visible == true);
            _lblEstadoRodadaAEscolher.Text = _roundStoreAEscolherCorrompido
                ? "Estatísticas indisponíveis: arquivo v2 inválido"
                : rodada != null ? "Seleção em andamento" : "Para receber a recomendação, inicie uma NOVA SELEÇÃO.";
            AtualizarLayoutIndicadoresAvaliacaoAEscolher();
            pnlHeader.Height = emAEscolher || _lblRecomendacaoImportarBanda.Visible ? 84 : 64;

            if (registrarMudancaVisual
                && (_ultimoTotalEscutadasExibido != totalEscutadas || _ultimoIndicadorEscutadasVisivel != mostrarEscutadas))
            {
                LogService.GravarEventoDiagnostico("[AE-ESCUTADAS] Evento=Indicador Valor=" + totalEscutadas
                    + " Visivel=" + mostrarEscutadas + " PlaylistAtualId=" + _currentPlaylistId
                    + " PlayerState=" + (_player?.IsPlaying == true ? "PLAYING" : (_player?.IsPaused == true ? "PAUSED" : "STOPPED")));
                _ultimoTotalEscutadasExibido = totalEscutadas;
                _ultimoIndicadorEscutadasVisivel = mostrarEscutadas;
            }
        }

        private void ModernSeekBar1_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right || modernSeekBar1 == null || modernSeekBar1.Width <= 0)
            {
                return;
            }

            var track = _player?.CurrentTrack;
            if (track == null || _player.TotalTime.TotalSeconds <= 0)
            {
                return;
            }

            _percentualCorteBarra = Math.Max(0, Math.Min(1, (double)e.X / modernSeekBar1.Width));
            _itemMarcarCorteBarra.Text = _percentualCorteBarra < 0.5
                ? "Marcar inicio aqui"
                : "Marcar o final aqui";

            _menuCorteBarra.Show(modernSeekBar1, e.Location);
        }

        private void MarcarCorteNaPosicaoDaBarra()
        {
            var track = _player?.CurrentTrack;
            if (track == null || _player.TotalTime.TotalSeconds <= 0)
            {
                return;
            }

            int segundo = (int)Math.Round(_player.TotalTime.TotalSeconds * _percentualCorteBarra);
            if (_percentualCorteBarra < 0.5)
            {
                track.CutIni = Math.Max(0, segundo);
                _trackCutIni = track.CutIni;
                lblStatus.Text = $"Inicio marcado em {SegundosParaTextoCurto(track.CutIni)}";
            }
            else
            {
                int total = (int)Math.Round(_player.TotalTime.TotalSeconds);
                track.CutFim = Math.Max(0, Math.Min(total, segundo));
                _trackCutFim = track.CutFim;
                lblStatus.Text = $"Final marcado em {SegundosParaTextoCurto(track.CutFim)}";
            }

            _trackRepo.AtualizarCortesMusica(track.Id, track.CutIni, track.CutFim);
            lblStatus.ForeColor = Color.Gold;
            modernSeekBar1.Invalidate();
            lvTracks.Refresh();
        }

        private string SegundosParaTextoCurto(int segundos)
        {
            if (segundos < 0) segundos = 0;
            return TimeSpan.FromSeconds(segundos).ToString(@"mm\:ss");
        }

        private void AtualizarIndicadorProximaProgramacao()
        {
            if (_lblProximaProgramacao == null)
            {
                return;
            }

            if (chkToggleProg == null || !chkToggleProg.Checked)
            {
                _lblProximaProgramacao.Visible = false;
                _ultimaAtualizacaoProximaProgramacao = DateTime.Now;
                return;
            }

            try
            {
                var proxima = ObterProximaProgramacao();
                if (proxima == null)
                {
                    _lblProximaProgramacao.Text = "Próxima: nenhuma programação";
                }
                else
                {
                    _lblProximaProgramacao.Text = $"Próxima: {proxima.Value.Quando:HH:mm} - {proxima.Value.NomeLista}";
                }

                _lblProximaProgramacao.Visible = true;
                _ultimaAtualizacaoProximaProgramacao = DateTime.Now;
            }
            catch (Exception ex)
            {
                LogService.GravarErro("AtualizarIndicadorProximaProgramacao", ex);
                _lblProximaProgramacao.Text = "Próxima: erro ao carregar";
                _lblProximaProgramacao.Visible = true;
            }
        }

        private (DateTime Quando, string NomeLista)? ObterProximaProgramacao()
        {
            if (_progRepo == null)
            {
                return null;
            }

            var programacoes = _progRepo.ListarProgramacao();
            if (programacoes == null || programacoes.Count == 0)
            {
                return null;
            }

            DateTime agora = DateTime.Now;
            DateTime? melhorData = null;
            string melhorNome = null;

            foreach (var programacao in programacoes)
            {
                for (int dias = 0; dias <= 7; dias++)
                {
                    DateTime data = agora.Date.AddDays(dias);
                    if (!ProgramacaoValeParaDia(programacao, data.DayOfWeek))
                    {
                        continue;
                    }

                    DateTime quando = data.Add(programacao.HorarioInicio.TimeOfDay);
                    if (quando <= agora)
                    {
                        continue;
                    }

                    if (!melhorData.HasValue || quando < melhorData.Value)
                    {
                        melhorData = quando;
                        melhorNome = programacao.NomePlaylist;
                    }

                    break;
                }
            }

            return melhorData.HasValue
                ? (melhorData.Value, melhorNome ?? "Lista sem nome")
                : ((DateTime, string)?)null;
        }

        private bool ProgramacaoValeParaDia(ProgramacaoModel programacao, DayOfWeek dia)
        {
            switch (programacao.Periodicidade)
            {
                case 1:
                    return true;
                case 2:
                    return dia >= DayOfWeek.Monday && dia <= DayOfWeek.Friday;
                case 3:
                    return dia == DayOfWeek.Saturday;
                case 4:
                    return dia == DayOfWeek.Sunday;
                default:
                    return false;
            }
        }

        #region Inicializacao

        private void ConfigurarEventosDeTela()
        {
            this.Resize += (s, e) => AtualizarTamanhoDasFontes();

            // BotÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes de controle
            btnPlay.Click += BtnPlay_Click;
            btnPause.Visible = false;
            // btnNext.Click += (s, e) => _player.Next();

            // Duplo clique na lista para tocar
            lvTracks.DoubleClick += (s, e) =>
            {
                if (lvTracks.SelectedIndices.Count > 0)
                {
                    int indiceVisual = lvTracks.SelectedIndices[0];
                    if (indiceVisual < 0 || indiceVisual >= _allTracks.Count)
                        return;

                    Track trackClicada = _allTracks[indiceVisual];
                    if (trackClicada == null)
                        return;

                    try
                    {
                        int indicePlayerAntes = _player?.CurrentIndex ?? -1;
                        int? trackTocandoAntes = _player?.CurrentPlaybackTrackId;
                        LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=Solicitacao TrackId={trackClicada.Id} IndiceVisual={indiceVisual} IndicePlayerAntes={indicePlayerAntes} TrackTocandoAntes={trackTocandoAntes?.ToString() ?? "null"}");

                        Track trackBanco = null;
                        bool existeNoBanco = false;
                        bool bancoConsultado = false;
                        bool vinculadoAEscolher = false;
                        bool vinculoConsultado = false;
                        try
                        {
                            trackBanco = _trackRepo?.GetTrackById(trackClicada.Id);
                            bancoConsultado = _trackRepo != null;
                            existeNoBanco = trackBanco != null;
                            if (ListaAtualEhAEscolher() && _currentPlaylistId > 0 && _trackRepo != null)
                            {
                                vinculadoAEscolher = _trackRepo.ExisteVinculoMusicaLista(trackClicada.Id, _currentPlaylistId);
                                vinculoConsultado = true;
                            }
                        }
                        catch (Exception exBanco)
                        {
                            LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=ConsultaBanco TrackId={trackClicada.Id} Resultado=FALHA Tipo={exBanco.GetType().Name} Motivo={exBanco.Message}");
                        }

                        if (trackBanco != null && !string.Equals(trackClicada.FilePath, trackBanco.FilePath, StringComparison.OrdinalIgnoreCase))
                        {
                            LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=CaminhoDivergente TrackId={trackClicada.Id} CaminhoLista={trackClicada.FilePath ?? ""} CaminhoBanco={trackBanco.FilePath ?? ""}");
                            trackClicada.FilePath = trackBanco.FilePath;
                        }

                        bool existeArquivo = !string.IsNullOrWhiteSpace(trackClicada.FilePath) && File.Exists(trackClicada.FilePath);
                        bool existeNaColecaoPlayer = _player?.ContainsTrackInPlaylist(trackClicada.Id) ?? false;
                        string existeNoBancoTexto = bancoConsultado ? existeNoBanco.ToString() : "INDETERMINADO";
                        LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=Validacao TrackId={trackClicada.Id} ExisteNoBanco={existeNoBancoTexto} VinculadoAEscolher={(vinculoConsultado ? vinculadoAEscolher.ToString() : "NAO_APLICAVEL")} ArquivoExiste={existeArquivo} Caminho={trackClicada.FilePath ?? ""} DurationMs={trackClicada.Duration.TotalMilliseconds:0} ExisteNaColecaoPlayer={existeNaColecaoPlayer}");

                        if (bancoConsultado && !existeNoBanco)
                        {
                            string motivoBanco = "A música selecionada não consta mais no cadastro e a lista precisa ser atualizada.";
                            LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=Reproducao TrackId={trackClicada.Id} Resultado=FALHA Motivo=TrackIdAusenteNoBanco");
                            LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=AvisoUsuario TrackId={trackClicada.Id} Motivo=TrackIdAusenteNoBanco AvisoExibido=True");
                            MessageBox.Show(this, motivoBanco, "XP3 - Música indisponível", MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }

                        string motivoFalha = null;
                        bool iniciou = _player != null && _player.TryPlayTrackById(trackClicada.Id, indiceVisual, true, _allTracks, out motivoFalha);
                        if (_player == null)
                            motivoFalha = "O serviço de áudio não está disponível.";

                        if (!iniciou)
                        {
                            motivoFalha = string.IsNullOrWhiteSpace(motivoFalha)
                                ? "Consulte o VER LOG para obter mais informações."
                                : motivoFalha;
                            LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=Reproducao TrackId={trackClicada.Id} Resultado=FALHA Motivo={motivoFalha}");

                            string tituloMensagem;
                            string mensagem;
                            if (!existeArquivo)
                            {
                                tituloMensagem = "XP3 - Não foi possível tocar a música";
                                mensagem = "O arquivo desta música não foi encontrado no caminho cadastrado.\r\n\r\n" +
                                    "Música: " + trackClicada.Title + "\r\n" +
                                    "Caminho: " + (trackClicada.FilePath ?? "(não cadastrado)") + "\r\n\r\n" +
                                    "A música permanecerá na playlist.";
                            }
                            else if (motivoFalha.IndexOf("sincronizada", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                tituloMensagem = "XP3 - Música indisponível";
                                mensagem = "A música selecionada não está sincronizada com a lista de reprodução.\r\n\r\nA lista será atualizada. Tente novamente.";
                            }
                            else
                            {
                                tituloMensagem = "XP3 - Não foi possível tocar a música";
                                mensagem = "O arquivo foi localizado, mas o player não conseguiu abri-lo.\r\n\r\n" +
                                    "Música: " + trackClicada.Title + "\r\n" +
                                    "Motivo: " + motivoFalha + "\r\n\r\n" +
                                    "A música permanecerá na playlist.";
                            }

                            LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=AvisoUsuario TrackId={trackClicada.Id} Motivo={motivoFalha} AvisoExibido=True");
                            MessageBox.Show(this, mensagem, tituloMensagem, MessageBoxButtons.OK, MessageBoxIcon.Information);
                            return;
                        }

                        LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=Reproducao TrackId={trackClicada.Id} Resultado=SUCESSO Motivo=TrackIdConfirmado");
                    }
                    catch (Exception exDoubleClick)
                    {
                        LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=Reproducao TrackId={trackClicada.Id} Resultado=FALHA Motivo={exDoubleClick.Message}");
                        LogService.GravarEventoDiagnostico($"[AE-DUPLO-CLIQUE] Evento=AvisoUsuario TrackId={trackClicada.Id} Motivo=ErroInesperado AvisoExibido=True");
                        MessageBox.Show(this,
                            "Não foi possível reproduzir a música selecionada.\r\n\r\nConsulte o VER LOG para obter mais informações.",
                            "XP3 - Falha na reprodução",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Warning);
                        // Mostra o erro no status em vez de MessageBox
                        if (lblStatus != null)
                        {
                            lblStatus.ForeColor = Color.Salmon;
                            lblStatus.Text = "Não foi possível reproduzir a música selecionada.";
                        }

                    }
                    if (spectrum != null)
                    {
                        spectrum.setaFator(1.0f);
                    }
                }
            };

            AtualizarTextoBotaoPlay();

            // Drag and Drop
            lvTracks.DragEnter += (s, e) =>
            {
                if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
            };
            lvTracks.DragDrop += LvTracks_DragDrop;

            lvTracks.MouseClick += LvTracks_MouseClick;

            lvTracks.MouseMove += (s, e) =>
            {
                var info = lvTracks.HitTest(e.Location);
                if (info.Item != null && info.SubItem != null && info.Item.SubItems.IndexOf(info.SubItem) == 4 && info.SubItem.Text == "[ APAGAR ]")
                {
                    lvTracks.Cursor = Cursors.Hand;
                }
                else
                {
                    lvTracks.Cursor = Cursors.Default;
                }
            };

        }

        private void ConfigurarBotaoApagar()
        {
            btnApagarErro = new Button();
            btnApagarErro.Text = "[ APAGAR ]";
            btnApagarErro.ForeColor = Color.Red;
            btnApagarErro.BackColor = Color.Black; // Combina com seu fundo escuro
            btnApagarErro.FlatStyle = FlatStyle.Flat;
            btnApagarErro.FlatAppearance.BorderSize = 0;
            btnApagarErro.Font = new Font("Segoe UI", 8, FontStyle.Bold);
            btnApagarErro.AutoSize = true;
            btnApagarErro.Visible = false;
            btnApagarErro.Cursor = Cursors.Hand;

            // O SEGREDO: Adicionamos o botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o ao MESMO lugar onde estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ o label de status
            // Se o lblStatus estiver dentro de um Painel, o botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o entrarÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ lÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ tambÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©m
            if (lblStatus.Parent != null)
            {
                lblStatus.Parent.Controls.Add(btnApagarErro);
                btnApagarErro.BringToFront();
            }
            else
            {
                this.Controls.Add(btnApagarErro);
            }

            btnApagarErro.Click += BtnApagarErro_Click;
        }

        private void CarregarConfiguracoes()
        {
            try
            {
                // 1. Define o caminho do arquivo config.ini na pasta do executÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡vel
                string caminhoIni = Path.Combine(Application.StartupPath, "config.ini");

                // 2. Instancia o serviÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§o de INI apontando para o arquivo correto
                var ini = new IniFileService(caminhoIni);

                // 3. LÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âª os caminhos do arquivo [Setup]
                // O terceiro parÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢metro ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© o valor padrÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o caso a chave nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o exista no arquivo
                string dbPath = ini.Read("Setup", "DatabasePath", @"D:\Prog\XP3\Mp3PlayerWinForms_Project\Mp3PlayerWinForms\player.db");
                string pastaBase = ini.Read("Setup", "PastaBase", "D:\\Mp3");

                // 4. Atribui ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â  classe global AppConfig para que o Database.cs consiga ler
                AppConfig.DatabasePath = dbPath;
                AppConfig.PastaBase = pastaBase;

                // Opcional: Log para o console de saÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â­da do Visual Studio para conferÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncia
                System.Diagnostics.Debug.WriteLine($"[CONFIG] Banco: {AppConfig.DatabasePath}");
                System.Diagnostics.Debug.WriteLine($"[CONFIG] Pasta Base: {AppConfig.PastaBase}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("Erro ao carregar configurações do arquivo INI: " + ex.Message,
                                "Erro de Configuração", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void InicializarSpectrumSeNecessario()
        {
            if (_menuVisualizador == null)
                ConfigurarMenuVisualizador();

            if (spectrum == null)
            {
                spectrum = new XP3.Controls.SpectrumControl();
                spectrum.BackColor = Color.Black;
                spectrum.Dock = DockStyle.Fill;
                spectrum.DoubleClicked += Spectrum_DoubleClicked;
                spectrum.MouseClick += Spectrum_Clicked;
                spectrum.ContextMenuStrip = _menuVisualizador;
                pnlSpectrumHost.Controls.Add(spectrum);
                RegistrarDiagnosticoSpectrum("Evento=ControleCriado Modo=Spectrum Controle="
                    + spectrum.GetType().Name + " Parent=" + pnlSpectrumHost.Name);
            }

            pnlSpectrumHost.Visible = true;

            if (visualizacaoCordas == null)
            {
                visualizacaoCordas = new VisualizacaoCordasControl();
                visualizacaoCordas.Dock = DockStyle.Bottom;
                visualizacaoCordas.Height = 120;
                visualizacaoCordas.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoCordas.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoOsciloscopio == null)
            {
                visualizacaoOsciloscopio = new VisualizacaoOsciloscopioControl();
                visualizacaoOsciloscopio.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoOsciloscopio.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoOsciloscopioTriplo == null)
            {
                visualizacaoOsciloscopioTriplo = new VisualizacaoOsciloscopioTriploControl();
                visualizacaoOsciloscopioTriplo.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoOsciloscopioTriplo.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoAurora == null)
            {
                visualizacaoAurora = new VisualizacaoAuroraControl();
                visualizacaoAurora.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoAurora.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoMargaridas == null)
            {
                visualizacaoMargaridas = new VisualizacaoMargaridasControl();
                visualizacaoMargaridas.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoMargaridas.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoCristais == null)
            {
                visualizacaoCristais = new VisualizacaoCristaisControl();
                visualizacaoCristais.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoCristais.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoHomenzinhos == null)
            {
                visualizacaoHomenzinhos = new VisualizacaoHomenzinhosControl();
                visualizacaoHomenzinhos.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoHomenzinhos.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoDancarinos == null)
            {
                visualizacaoDancarinos = new VisualizacaoDancarinosControl();
                visualizacaoDancarinos.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoDancarinos.ContextMenuStrip = _menuVisualizador;
            }

            if (visualizacaoFutebo == null)
            {
                visualizacaoFutebo = new VisualizacaoFuteboControl();
                visualizacaoFutebo.DoubleClicked += Spectrum_DoubleClicked;
                visualizacaoFutebo.ContextMenuStrip = _menuVisualizador;
            }

            RegistrarCriacaoVisualizador("Spectrum", spectrum);
            RegistrarCriacaoVisualizador("Cordas", visualizacaoCordas);
            RegistrarCriacaoVisualizador("Osciloscopio", visualizacaoOsciloscopio);
            RegistrarCriacaoVisualizador("OsciloscopioTriplo", visualizacaoOsciloscopioTriplo);
            RegistrarCriacaoVisualizador("Aurora", visualizacaoAurora);
            RegistrarCriacaoVisualizador("Margaridas", visualizacaoMargaridas);
            RegistrarCriacaoVisualizador("Cristais", visualizacaoCristais);
            RegistrarCriacaoVisualizador("Homenzinhos", visualizacaoHomenzinhos);
            RegistrarCriacaoVisualizador("Dancarinos", visualizacaoDancarinos);
            RegistrarCriacaoVisualizador("Futebo", visualizacaoFutebo);

            spectrum.setaFator(1.0f);
        }

        private void RegistrarCriacaoVisualizador(string modo, Control controle)
        {
            if (controle == null || !_visualizadoresCriadosLogados.Add(modo))
                return;

            RegistrarDiagnosticoSpectrum("Evento=ControleCriado Modo=" + modo
                + " Controle=" + controle.GetType().Name
                + " Parent=" + (controle.Parent == null ? "null" : controle.Parent.Name));
        }

        private void SalvarPreferenciaVisualizacao(string tipo)
        {
            if (_iniService == null || string.IsNullOrEmpty(tipo))
                return;

            try
            {
                _iniService.Write("Visualizacao", "Tipo", tipo);
                string salvo = _iniService.Read("Visualizacao", "Tipo", string.Empty);
                RegistrarDiagnosticoSpectrum("Evento=PreferenciaSalva Modo=" + tipo
                    + " Resultado=" + (string.Equals(salvo, tipo, StringComparison.OrdinalIgnoreCase) ? "SUCESSO" : "FALHA_VERIFICACAO"));
            }
            catch (Exception ex)
            {
                RegistrarDiagnosticoSpectrum("Evento=PreferenciaSalva Modo=" + tipo + " Resultado=FALHA Motivo=" + ex.GetType().Name);
            }
            Debug.WriteLine("[VISUAL/PREF] Salvando=" + tipo);
        }

        private void RegistrarDiagnosticoSpectrum(string detalhes)
        {
            LogService.GravarEventoDiagnostico("[SPECTRUM-PERSIST] " + detalhes);
        }

        private void RestaurarPreferenciaVisualizacao()
        {
            if (_preferenciaVisualizacaoRestaurada || _iniService == null)
                return;

            _preferenciaVisualizacaoRestaurada = true;
            string salvo;
            try
            {
                salvo = _iniService.Read("Visualizacao", "Tipo", "Spectrum");
                RegistrarDiagnosticoSpectrum("Evento=PreferenciaCarregada Modo="
                    + (string.IsNullOrWhiteSpace(salvo) ? "Spectrum" : salvo.Trim()) + " Origem=config.ini");
            }
            catch (Exception ex)
            {
                salvo = "Spectrum";
                RegistrarDiagnosticoSpectrum("Evento=Falha Operacao=CarregarPreferencia Motivo=" + ex.GetType().Name);
            }
            if (string.IsNullOrWhiteSpace(salvo))
                salvo = "Spectrum";

            string tipo = salvo.Trim();
            if (!string.Equals(tipo, "Spectrum", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Cordas", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Osciloscopio", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "OsciloscopioTriplo", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Aurora", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Margaridas", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Cristais", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Homenzinhos", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Dancarinos", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(tipo, "Futebo", StringComparison.OrdinalIgnoreCase))
            {
                Debug.WriteLine("[VISUAL/PREF] Valor invalido='" + salvo + "' fallback=Spectrum");
                RegistrarDiagnosticoSpectrum("Evento=Fallback ModoSolicitado=" + tipo + " Motivo=VALOR_INVALIDO");
                tipo = "Spectrum";
            }

            bool restaurada = false;
            InicializarSpectrumSeNecessario();
            if (string.Equals(tipo, "Spectrum", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(spectrum, "Spectrum", false) || ObterVisualizadorAtivo() == spectrum;
            else if (string.Equals(tipo, "Cordas", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoCordas, "Cordas", false);
            else if (string.Equals(tipo, "Osciloscopio", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoOsciloscopio, "Osciloscopio", false);
            else if (string.Equals(tipo, "OsciloscopioTriplo", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoOsciloscopioTriplo, "OsciloscopioTriplo", false);
            else if (string.Equals(tipo, "Aurora", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoAurora, "Aurora", false);
            else if (string.Equals(tipo, "Margaridas", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoMargaridas, "Margaridas", false);
            else if (string.Equals(tipo, "Cristais", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoCristais, "Cristais", false);
            else if (string.Equals(tipo, "Homenzinhos", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoHomenzinhos, "Homenzinhos", false);
            else if (string.Equals(tipo, "Dancarinos", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoDancarinos, "Dancarinos", false);
            else if (string.Equals(tipo, "Futebo", StringComparison.OrdinalIgnoreCase))
                restaurada = SubstituirVisualizadorAtivo(visualizacaoFutebo, "Futebo", false);

            if (restaurada)
            {
                RegistrarDiagnosticoSpectrum("Evento=VisualizacaoAplicada Modo=" + tipo + " Resultado=SUCESSO");
                RegistrarEstadoVisualizador(tipo, ObterVisualizadorAtivo());
                Debug.WriteLine("[VISUAL/PREF] Restaurada=" + tipo);
            }
            else
            {
                RegistrarDiagnosticoSpectrum("Evento=Fallback ModoSolicitado=" + tipo + " Motivo=APLICACAO_FALHOU");
                SubstituirVisualizadorAtivo(spectrum, "Spectrum", false);
                RegistrarEstadoVisualizador("Spectrum", spectrum);
            }
        }

        private static string ObterNomeVisualizador(Control visualizador)
        {
            if (visualizador is VisualizacaoCordasControl) return "Cordas";
            if (visualizador is VisualizacaoOsciloscopioControl) return "Osciloscopio";
            if (visualizador is VisualizacaoOsciloscopioTriploControl) return "OsciloscopioTriplo";
            if (visualizador is VisualizacaoAuroraControl) return "Aurora";
            if (visualizador is VisualizacaoMargaridasControl) return "Margaridas";
            if (visualizador is VisualizacaoCristaisControl) return "Cristais";
            if (visualizador is VisualizacaoHomenzinhosControl) return "Homenzinhos";
            if (visualizador is VisualizacaoDancarinosControl) return "Dancarinos";
            if (visualizador is VisualizacaoFuteboControl) return "Futebo";
            return visualizador is SpectrumControl ? "Spectrum" : "Desconhecido";
        }

        private void RegistrarEstadoVisualizador(string modo, Control visualizador)
        {
            if (visualizador == null)
            {
                RegistrarDiagnosticoSpectrum("Evento=EstadoVisual Modo=" + modo + " Visible=False ParentVisible=False HandleCreated=False Bounds=0,0,0,0 IsDisposed=True");
                return;
            }

            RegistrarDiagnosticoSpectrum("Evento=EstadoVisual Modo=" + modo
                + " Visible=" + visualizador.Visible
                + " ParentVisible=" + (visualizador.Parent != null && visualizador.Parent.Visible)
                + " HandleCreated=" + visualizador.IsHandleCreated
                + " Bounds=" + visualizador.Bounds
                + " IsDisposed=" + visualizador.IsDisposed
                + " Parent=" + (visualizador.Parent == null ? "null" : visualizador.Parent.Name));
        }

        private void GarantirVisualizadorInlinePronto()
        {
            Control ativo = ObterVisualizadorAtivo();
            if (ativo == null || ativo.IsDisposed || VisualizadorEstaNaAppBar())
                return;

            if (ativo.Parent != pnlSpectrumHost)
            {
                if (ativo.Parent != null)
                    ativo.Parent.Controls.Remove(ativo);
                pnlSpectrumHost.Controls.Add(ativo);
            }

            pnlSpectrumHost.Visible = true;
            ativo.Dock = DockStyle.Fill;
            ativo.Visible = true;
            pnlSpectrumHost.PerformLayout();
            ativo.PerformLayout();
            ativo.Invalidate();
            RegistrarEstadoVisualizador(ObterNomeVisualizador(ativo), ativo);
        }

        private void RegistrarRenderizacaoVisualizador(Control visualizador)
        {
            string modo = ObterNomeVisualizador(visualizador);
            if (string.IsNullOrEmpty(modo) || modo == "Desconhecido"
                || string.Equals(_ultimoModoRenderizacaoLogado, modo, StringComparison.Ordinal))
                return;

            _ultimoModoRenderizacaoLogado = modo;
            RegistrarDiagnosticoSpectrum("Evento=RenderizacaoIniciada Modo=" + modo);
        }
        private void ConfigurarMenuVisualizador()
        {
            _menuVisualizador = new ContextMenuStrip();
            _menuSpectrum = new ToolStripMenuItem("Spectrum");
            _menuCordas = new ToolStripMenuItem("Cordas");
            _menuOsciloscopio = new ToolStripMenuItem("Osciloscópio");
            _menuOsciloscopioTriplo = new ToolStripMenuItem("Osciloscópio Triplo");
            _menuAurora = new ToolStripMenuItem("Aurora");
            _menuMargaridas = new ToolStripMenuItem("Margaridas");
            _menuCristais = new ToolStripMenuItem("Cristais");
            _menuHomenzinhos = new ToolStripMenuItem("Homenzinhos");
            _menuDancarinos = new ToolStripMenuItem("Dançarinos");
            _menuFutebo = new ToolStripMenuItem("Futebo");
            _menuOsciloscopio.Enabled = true;
            _menuOsciloscopio.Click += (s, e) => SelecionarVisualizacaoOsciloscopio();
            _menuOsciloscopioTriplo.Click += (s, e) => SelecionarVisualizacaoOsciloscopioTriplo();
            _menuAurora.Click += (s, e) => SelecionarVisualizacaoAurora();
            _menuMargaridas.Click += (s, e) => SelecionarVisualizacaoMargaridas();
            _menuCristais.Click += (s, e) => SelecionarVisualizacaoCristais();
            _menuHomenzinhos.Click += (s, e) => SelecionarVisualizacaoHomenzinhos();
            _menuDancarinos.Click += (s, e) => SelecionarVisualizacaoDancarinos();
            _menuFutebo.Click += (s, e) => SelecionarVisualizacaoFutebo();

            _menuSpectrum.Click += (s, e) => SelecionarVisualizacaoSpectrum();
            _menuCordas.Click += (s, e) => SelecionarVisualizacaoCordas();

            _menuVisualizador.Items.Add(_menuSpectrum);
            _menuVisualizador.Items.Add(_menuCordas);
            _menuVisualizador.Items.Add(_menuOsciloscopio);
            _menuVisualizador.Items.Add(_menuOsciloscopioTriplo);
            _menuVisualizador.Items.Add(_menuAurora);
            _menuVisualizador.Items.Add(_menuMargaridas);
            _menuVisualizador.Items.Add(_menuCristais);
            _menuVisualizador.Items.Add(_menuHomenzinhos);
            _menuVisualizador.Items.Add(_menuDancarinos);
            _menuVisualizador.Items.Add(_menuFutebo);
            _menuVisualizador.Opening += MenuVisualizador_Opening;
        }

        private void MenuVisualizador_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            Control ativo = ObterVisualizadorAtivo();
            bool spectrumAtivo = ativo == spectrum;
            bool cordasAtivo = ativo == visualizacaoCordas;
            bool osciloscopioAtivo = ativo == visualizacaoOsciloscopio;
            bool osciloscopioTriploAtivo = ativo == visualizacaoOsciloscopioTriplo;
            bool auroraAtiva = ativo == visualizacaoAurora;
            bool margaridasAtiva = ativo == visualizacaoMargaridas;
            bool cristaisAtivo = ativo == visualizacaoCristais;
            bool homenzinhosAtivo = ativo == visualizacaoHomenzinhos;
            bool dancarinosAtivo = ativo == visualizacaoDancarinos;
            bool futeboAtivo = ativo == visualizacaoFutebo;

            if (_menuSpectrum != null)
                _menuSpectrum.Checked = spectrumAtivo;
            if (_menuCordas != null)
                _menuCordas.Checked = cordasAtivo;
            if (_menuOsciloscopio != null)
                _menuOsciloscopio.Checked = osciloscopioAtivo;
            if (_menuOsciloscopioTriplo != null)
                _menuOsciloscopioTriplo.Checked = osciloscopioTriploAtivo;
            if (_menuAurora != null)
                _menuAurora.Checked = auroraAtiva;
            if (_menuMargaridas != null)
                _menuMargaridas.Checked = margaridasAtiva;
            if (_menuCristais != null)
                _menuCristais.Checked = cristaisAtivo;
            if (_menuHomenzinhos != null)
                _menuHomenzinhos.Checked = homenzinhosAtivo;
            if (_menuDancarinos != null)
                _menuDancarinos.Checked = dancarinosAtivo;
            if (_menuFutebo != null)
                _menuFutebo.Checked = futeboAtivo;

            Debug.WriteLine("[VISUAL/MENU] Aberto ativo="
                + (spectrumAtivo ? "Spectrum" : cordasAtivo ? "Cordas" : osciloscopioAtivo ? "Osciloscopio" : osciloscopioTriploAtivo ? "OsciloscopioTriplo" : auroraAtiva ? "Aurora" : margaridasAtiva ? "Margaridas" : cristaisAtivo ? "Cristais" : homenzinhosAtivo ? "Homenzinhos" : dancarinosAtivo ? "Dancarinos" : futeboAtivo ? "Futebo" : "Desconhecido"));
        }

        private void SelecionarVisualizacaoSpectrum()
        {
            Debug.WriteLine("[VISUAL/MENU] Selecionado=Spectrum");
            if (!_visualizacaoCordasAtiva && !_visualizacaoOsciloscopioAtiva && !_visualizacaoOsciloscopioTriploAtiva && !_visualizacaoAuroraAtiva && !_visualizacaoMargaridasAtiva && !_visualizacaoCristaisAtiva && !_visualizacaoHomenzinhosAtiva && !_visualizacaoDancarinosAtiva && !_visualizacaoFuteboAtiva)
                return;

            SubstituirVisualizadorAtivo(spectrum, "Spectrum", true);
        }

        private void SelecionarVisualizacaoCordas()
        {
            Debug.WriteLine("[VISUAL/MENU] Selecionado=Cordas");
            if (_visualizacaoCordasAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoCordas, "Cordas", true);
        }

        private void SelecionarVisualizacaoOsciloscopio()
        {
            Debug.WriteLine("[VISUAL/MENU] Selecionado=Osciloscopio");
            if (_visualizacaoOsciloscopioAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoOsciloscopio, "Osciloscopio", true);
        }

        private void SelecionarVisualizacaoOsciloscopioTriplo()
        {
            Debug.WriteLine("[VISUAL] Selecionado OsciloscopioTriplo");
            if (_visualizacaoOsciloscopioTriploAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoOsciloscopioTriplo, "OsciloscopioTriplo", true);
        }

        private void SelecionarVisualizacaoAurora()
        {
            Debug.WriteLine("[VISUAL] Selecionado Aurora");
            if (_visualizacaoAuroraAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoAurora, "Aurora", true);
        }

        private void SelecionarVisualizacaoMargaridas()
        {
            Debug.WriteLine("[VISUAL] Selecionado Margaridas");
            if (_visualizacaoMargaridasAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoMargaridas, "Margaridas", true);
        }

        private void SelecionarVisualizacaoCristais()
        {
            Debug.WriteLine("[VISUAL] Selecionado Cristais");
            if (_visualizacaoCristaisAtiva)
                return;
            SubstituirVisualizadorAtivo(visualizacaoCristais, "Cristais", true);
        }


        private void SelecionarVisualizacaoHomenzinhos()
        {
            Debug.WriteLine("[VISUAL] Selecionado Homenzinhos");
            if (_visualizacaoHomenzinhosAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoHomenzinhos, "Homenzinhos", true);
        }

        private void SelecionarVisualizacaoDancarinos()
        {
            Debug.WriteLine("[VISUAL] Selecionado Dancarinos");
            if (_visualizacaoDancarinosAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoDancarinos, "Dancarinos", true);
        }

        private void SelecionarVisualizacaoFutebo()
        {
            Debug.WriteLine("[VISUAL/MENU] Selecionado=Futebo");
            if (_visualizacaoFuteboAtiva)
                return;

            SubstituirVisualizadorAtivo(visualizacaoFutebo, "Futebo", true);
        }

        private void Spectrum_Clicked(object sender, MouseEventArgs e)
        {
            this.FazSpectrum = true;
        }

        private Control ObterVisualizadorAtivo()
        {
            if (_visualizacaoOsciloscopioAtiva)
                return visualizacaoOsciloscopio;
            if (_visualizacaoCordasAtiva)
                return visualizacaoCordas;
            if (_visualizacaoOsciloscopioTriploAtiva)
                return visualizacaoOsciloscopioTriplo;
            if (_visualizacaoAuroraAtiva)
                return visualizacaoAurora;
            if (_visualizacaoMargaridasAtiva)
                return visualizacaoMargaridas;
            if (_visualizacaoCristaisAtiva)
                return visualizacaoCristais;
            if (_visualizacaoHomenzinhosAtiva)
                return visualizacaoHomenzinhos;
            if (_visualizacaoDancarinosAtiva)
                return visualizacaoDancarinos;
            if (_visualizacaoFuteboAtiva)
                return visualizacaoFutebo;
            return spectrum;
        }

        private void AlternarVisualizadorSpectrumCordas()
        {
            InicializarSpectrumSeNecessario();
            if (_visualizacaoCordasAtiva || _visualizacaoOsciloscopioAtiva)
                SubstituirVisualizadorAtivo(spectrum, "Spectrum", false);
            else
                SubstituirVisualizadorAtivo(visualizacaoCordas, "Cordas", false);
        }

        private bool SubstituirVisualizadorAtivo(Control proximo, string nomeNovo, bool salvarPreferencia)
        {
            InicializarSpectrumSeNecessario();

            Control atual = ObterVisualizadorAtivo();
            Control hostAtual = atual == null ? null : atual.Parent;
            if (atual == null || hostAtual == null || proximo == null || atual == proximo)
                return false;

            DockStyle dockAtual = atual.Dock;
            Rectangle boundsAtual = atual.Bounds;
            AnchorStyles anchorAtual = atual.Anchor;
            Padding marginAtual = atual.Margin;
            Padding paddingAtual = atual.Padding;
            int childIndexAtual = hostAtual.Controls.GetChildIndex(atual);
            // Control.Visible also becomes false when an ancestor form is not shown yet.
            // There is no user-facing hide mode for this visualizer area.
            bool visivelAtual = true;
            int tabIndexAtual = atual.TabIndex;
            string nomeAtual = atual is VisualizacaoCordasControl
                ? "Cordas"
                : atual is VisualizacaoOsciloscopioControl ? "Osciloscopio"
                : atual is VisualizacaoOsciloscopioTriploControl ? "OsciloscopioTriplo"
                : atual is VisualizacaoAuroraControl ? "Aurora"
                : atual is VisualizacaoMargaridasControl ? "Margaridas"
                : atual is VisualizacaoCristaisControl ? "Cristais"
                : atual is VisualizacaoHomenzinhosControl ? "Homenzinhos"
                : atual is VisualizacaoDancarinosControl ? "Dancarinos"
                : atual is VisualizacaoFuteboControl ? "Futebo" : "Spectrum";
            Debug.WriteLine("[VISUAL/LAYOUT] atual=" + nomeAtual
                + " parent=" + hostAtual.Name
                + " dock=" + dockAtual
                + " bounds=" + boundsAtual
                + " height=" + boundsAtual.Height
                + " childIndex=" + childIndexAtual);

            hostAtual.SuspendLayout();
            try
            {
                hostAtual.Controls.Remove(atual);
                hostAtual.Controls.Add(proximo);

                proximo.Dock = dockAtual;
                proximo.Anchor = anchorAtual;
                proximo.Margin = marginAtual;
                proximo.Padding = paddingAtual;
                proximo.TabIndex = tabIndexAtual;
                proximo.Visible = visivelAtual;

                if (dockAtual == DockStyle.None)
                    proximo.Bounds = boundsAtual;
                else if (dockAtual == DockStyle.Top || dockAtual == DockStyle.Bottom)
                    proximo.Height = boundsAtual.Height;
                else if (dockAtual == DockStyle.Left || dockAtual == DockStyle.Right)
                    proximo.Width = boundsAtual.Width;

                hostAtual.Controls.SetChildIndex(proximo, childIndexAtual);
            }
            finally
            {
                hostAtual.ResumeLayout(true);
            }

            hostAtual.PerformLayout();
            proximo.PerformLayout();
            proximo.Invalidate();

            _visualizacaoCordasAtiva = proximo == visualizacaoCordas;
            _visualizacaoOsciloscopioAtiva = proximo == visualizacaoOsciloscopio;
            _visualizacaoOsciloscopioTriploAtiva = proximo == visualizacaoOsciloscopioTriplo;
            _visualizacaoAuroraAtiva = proximo == visualizacaoAurora;
            _visualizacaoMargaridasAtiva = proximo == visualizacaoMargaridas;
            _visualizacaoCristaisAtiva = proximo == visualizacaoCristais;
            _visualizacaoHomenzinhosAtiva = proximo == visualizacaoHomenzinhos;
            _visualizacaoDancarinosAtiva = proximo == visualizacaoDancarinos;
            _visualizacaoFuteboAtiva = proximo == visualizacaoFutebo;
            Debug.WriteLine("[VISUAL/LAYOUT] novo=" + nomeNovo
                + " parent=" + hostAtual.Name
                + " dock=" + proximo.Dock
                + " bounds=" + proximo.Bounds
                + " height=" + proximo.Height
                + " childIndex=" + hostAtual.Controls.GetChildIndex(proximo));
            AtualizarAppBarStatus();
            if (salvarPreferencia)
                SalvarPreferenciaVisualizacao(nomeNovo);
            else
                RegistrarDiagnosticoSpectrum("Evento=SobrescritaEvitada Motivo=INICIALIZACAO Modo=" + nomeNovo);
            RegistrarEstadoVisualizador(nomeNovo, proximo);
            _ultimoModoRenderizacaoLogado = null;
            RegistrarDiagnosticoLayoutSpectrum("VisualizadorPosicionado");
            return true;
        }

        private void BtnPlay_Click(object sender, EventArgs e)
        {
            if (_player == null)
            {
                return;
            }

            if (_player.IsPlaying)
            {
                _player.TogglePlayPause();
            }
            else if (_player.IsPaused)
            {
                _player.TogglePlayPause();
            }
            else
            {
                if (lvTracks.SelectedIndices.Count > 0)
                {
                    CancelarRetornoAEscolherAposScan();
                    _player.Play(lvTracks.SelectedIndices[0], false, true);
                }
                else
                {
                    _player.TogglePlayPause();
                }
            }

            AtualizarTextoBotaoPlay();
        }

        private void AtualizarTextoBotaoPlay()
        {
            if (btnPlay == null)
            {
                return;
            }

            btnPlay.Text = _player != null && _player.IsPlaying ? "Pausa" : "Play";
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!IsHandleCreated)
                return;

            BeginInvoke(new Action(() =>
            {
                if (IsDisposed || Disposing)
                    return;

                if (!_preferenciaVisualizacaoRestaurada)
                    RestaurarPreferenciaVisualizacao();
                GarantirVisualizadorInlinePronto();
                RegistrarDiagnosticoLayoutSpectrum("OrdemPaineis");
            }));
        }
        private void SetupServices()
        {
            _player = new AudioPlayerService();
            AtualizarTextoBotaoPlay();
            _trackRepo = new TrackRepository();
            string configPath = Path.Combine(Application.StartupPath, "config.ini");
            RegistrarDiagnosticoSpectrum("Evento=Startup BaseDirectory=" + AppDomain.CurrentDomain.BaseDirectory
                + " ConfigPath=" + configPath
                + " ConfigEncontrado=" + File.Exists(configPath));
            _iniService = new IniFileService(configPath);
            CarregarCicloAvaliacaoAEscolher();
            CarregarRodadasAvaliacaoAEscolher();
            AplicarConfiguracaoVisualizadores();
            InicializarSpectrumSeNecessario();
            RestaurarPreferenciaVisualizacao();

            _progRepo = new ProgrammingRepository();
            CarregarContadorAprovadasDoDia();

            // --- NOVO: Captura o status do Auto-Cue ---
            _player.OnStatusCueChanged += (msg) =>
            {
                // Usamos BeginInvoke porque a anÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡lise de fim vem de uma Task em background
                if (lblStatusCue != null && !lblStatusCue.IsDisposed)
                {
                    ExecutarNoControleQuandoPronto(lblStatusCue, () =>
                    {
                        _statusAutoCueAtual = string.IsNullOrWhiteSpace(msg) ? string.Empty : msg.Trim();
                        AtualizarStatusCue();
                    });
                }
            };

            _player.StatusVolumeChanged += Player_StatusVolumeChanged;
            _player.TrackVezAtualizada += Player_TrackVezAtualizada;
            _player.TrackHistoricoRegistrado += Player_TrackHistoricoRegistrado;

            _player.TrackChanged += (s, track) => TratarMudancaDeFaixa(track);
            _player.TrackChanged += (s, track) => ExecutarNoUiThread(() =>
            {
                if (track == null
                    || _player?.CurrentPlaybackTrackId != track.Id
                    || _player?.CurrentTrack == null
                    || _player.CurrentTrack.Id != track.Id)
                {
                    LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=AvisoBloqueado Motivo=TRACK_CHANGED_ATRASADO TrackIdEvento={track?.Id.ToString() ?? "null"} TrackIdAtual={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"}");
                    return;
                }
                SincronizarContextoAvisoAEscolher30s(track, "TRACK_CHANGED");
                if (_trackIdAvisoAEscolher30s.HasValue
                    && (_player.PlaybackGeneration != _geracaoAvisoAEscolher30s))
                    CancelarAvisoAEscolher30s("TROCA_FAIXA");
            });
            _player.TrackFinishedNaturally += (s, track) => ProcessarFimNaturalDaFaixa(track);
            _player.SolicitarRetornoNormalAposFimNatural += Player_SolicitarRetornoNormalAposFimNatural;
            _player.TrackMaxVolMeasured += (trackId, maxVol) =>
            {
                ExecutarNoUiThread(() => AtualizarMaxVolDaGrid(trackId, maxVol));
            };

            if (spectrum != null)
            {
                spectrum.DoubleClicked += Spectrum_DoubleClicked;
            }

            _player.StereoWaveformDataReceived += (s, data) =>
            {
                if (!this.FazSpectrum || data == null)
                    return;

                RegistrarRenderizacaoVisualizador(ObterVisualizadorAtivo());

                if (_visualizacaoOsciloscopioTriploAtiva
                    && visualizacaoOsciloscopioTriplo != null
                    && !visualizacaoOsciloscopioTriplo.IsDisposed)
                {
                    ExecutarNoControleQuandoPronto(visualizacaoOsciloscopioTriplo,
                        () => visualizacaoOsciloscopioTriplo.UpdateData(data.Left, data.Right, data.Mix));
                }

                if (_visualizacaoHomenzinhosAtiva
                    && visualizacaoHomenzinhos != null
                    && !visualizacaoHomenzinhos.IsDisposed)
                {
                    ExecutarNoControleQuandoPronto(visualizacaoHomenzinhos,
                        () => visualizacaoHomenzinhos.UpdateStereoData(data.Left, data.Right));
                }

                if (_visualizacaoDancarinosAtiva
                    && visualizacaoDancarinos != null
                    && !visualizacaoDancarinos.IsDisposed)
                {
                    ExecutarNoControleQuandoPronto(visualizacaoDancarinos,
                        () => visualizacaoDancarinos.UpdateStereoData(data.Left, data.Right));
                }

                if (_visualizacaoFuteboAtiva
                    && visualizacaoFutebo != null
                    && !visualizacaoFutebo.IsDisposed)
                {
                    ExecutarNoControleQuandoPronto(visualizacaoFutebo,
                        () => visualizacaoFutebo.UpdateStereoData(data.Left, data.Right));
                }
            };
            _player.WaveformDataReceived += (s, data) =>
            {
                if (this.FazSpectrum
                    && _visualizacaoOsciloscopioAtiva
                    && visualizacaoOsciloscopio != null
                    && !visualizacaoOsciloscopio.IsDisposed)
                {
                    ExecutarNoControleQuandoPronto(visualizacaoOsciloscopio,
                        () => visualizacaoOsciloscopio.UpdateData(data));
                }
            };
            _player.FftDataReceived += (s, data) =>
            {
                // REGRA: Se o form principal estiver minimizado, NÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O atualizamos o spectrum pequeno
                if (this.FazSpectrum)
                {
                    if (data != null)
                        RegistrarRenderizacaoVisualizador(ObterVisualizadorAtivo());

                    if (_visualizacaoCordasAtiva)
                    {
                        if (visualizacaoCordas != null && !visualizacaoCordas.IsDisposed)
                        {
                            if (!_logCordasRecebido)
                            {
                                Debug.WriteLine("[CORDAS] UpdateData recebido len=" + (data == null ? 0 : data.Length));
                                _logCordasRecebido = true;
                            }
                            ExecutarNoControleQuandoPronto(visualizacaoCordas, () => visualizacaoCordas.UpdateData(data));
                        }
                    }
                    else if (_visualizacaoAuroraAtiva && visualizacaoAurora != null && !visualizacaoAurora.IsDisposed)
                    {
                        ExecutarNoControleQuandoPronto(visualizacaoAurora, () => visualizacaoAurora.UpdateData(data));
                    }
                    else if (_visualizacaoMargaridasAtiva && visualizacaoMargaridas != null && !visualizacaoMargaridas.IsDisposed)
                    {
                        EncaminharFftMargaridas(data);
                    }
                    else if (_visualizacaoCristaisAtiva && visualizacaoCristais != null && !visualizacaoCristais.IsDisposed)
                    {
                        ExecutarNoControleQuandoPronto(visualizacaoCristais, () => visualizacaoCristais.UpdateData(data));
                    }
                    else if (_visualizacaoHomenzinhosAtiva && visualizacaoHomenzinhos != null && !visualizacaoHomenzinhos.IsDisposed)
                    {
                        ExecutarNoControleQuandoPronto(visualizacaoHomenzinhos, () => visualizacaoHomenzinhos.UpdateData(data));
                    }
                    else if (_visualizacaoDancarinosAtiva && visualizacaoDancarinos != null && !visualizacaoDancarinos.IsDisposed)
                    {
                        ExecutarNoControleQuandoPronto(visualizacaoDancarinos, () => visualizacaoDancarinos.UpdateData(data));
                    }
                    else if (_visualizacaoFuteboAtiva && visualizacaoFutebo != null && !visualizacaoFutebo.IsDisposed)
                    {
                        ExecutarNoControleQuandoPronto(visualizacaoFutebo, () => visualizacaoFutebo.UpdateData(data));
                    }
                    else if (!_visualizacaoOsciloscopioAtiva && !_visualizacaoOsciloscopioTriploAtiva && !_visualizacaoAuroraAtiva && !_visualizacaoMargaridasAtiva && !_visualizacaoCristaisAtiva && !_visualizacaoHomenzinhosAtiva && !_visualizacaoDancarinosAtiva && !_visualizacaoFuteboAtiva && spectrum != null && !spectrum.IsDisposed)
                    {
                        ExecutarNoControleQuandoPronto(spectrum, () => spectrum.UpdateData(data));
                    }
                }

                if (_visualizerWindow != null && !_visualizerWindow.IsDisposed)
                {
                    ExecutarNoControleQuandoPronto(_visualizerWindow, () =>
                    {
                        _visualizerWindow.UpdateData(data, _picoMaximoDaSessao);
                    });
                }
            };

            _player.PlaybackError += (s, args) => TratarErroReproducao(args.Item1, args.Item2);

            timerProgresso.Tick += TimerProgresso_Tick;
            timerProgresso.Interval = 1000;
            timerProgresso.Start();

            // NOVO: Inicializa o VolumeControlService (depende de _player e lblStatus estarem prontos)
            _volumeControlService = new VolumeControlService(_player, lblStatus);

            // NOVO: Handlers para o controle de volume via teclado
            _player.PlaybackError += (s, args) => TratarErroReproducao(args.Item1, args.Item2);

            timerProgresso.Tick += TimerProgresso_Tick;
            timerProgresso.Interval = 1000;
            timerProgresso.Start();

            // NOVO: ServiÃƒÂ§o para controle de volume
            _volumeControlService = new VolumeControlService(_player, lblStatus);

            // NOVO: Handlers para o controle de volume via teclado
            void VolumeUpHandler()
            {
                ExecutarNoUiThread(() =>
                {
                    if (this.Minimizado==false)
                    {
                        _volumeControlService.IncreaseVolume();
                    }

                });
            }

            void VolumeDownHandler()
            {
                ExecutarNoUiThread(() =>
                {
                    if (this.Minimizado == false)
                    {
                        _volumeControlService.DecreaseVolume();
                    }

                });
            }

            //void VolumeDownHandler()
            //{
            //    ExecutarNoUiThread(() =>
            //    {
            //        _volumeControlService?.DecreaseVolume();
            //    });
            //}


            modernSeekBar1.SeekChanged += (s, porcentagem) =>
            {
                _player.SetPosition(porcentagem);
            };

            _hotkeyService = new GlobalHotkeyService(this.Handle);
            _hotkeyService.Register(Keys.Pause);
            _hotkeyService.Register(Keys.MediaPlayPause);

            _pollingService = new KeyPollingService();
            _pollingService.KeyPausePressed += () =>
            {
                this.BeginInvoke(new Action(() =>
                {
                    _player.TogglePlayPause();
                }));
            };

            // NOVO: Inicializa e assina o KeyMonitorService para controle de volume
            _keyMonitorService = new KeyMonitorService();
            _keyMonitorService.OnVolumeUp += VolumeUpHandler;
            _keyMonitorService.OnVolumeDown += VolumeDownHandler;
            _keyMonitorService.StartMonitoring();

            ConfigurarMenuMusica();
            ConfigurarMenuCorteBarra();

            _pollingService.Start();
            this.FormClosing += (s, e) => _hotkeyService.UnregisterAll();
            this.FormClosing += (s, e) => _keyMonitorService?.Dispose();

        }

        private void AtualizarMidiaFullscreen(int trackId)
        {
            if (!_emTelaCheia)
            {
                FecharMidiaFullscreen();
                return;
            }

            string videoPath = _trackRepo.GetTrackVideoPath(trackId);
            if (!string.IsNullOrWhiteSpace(videoPath) && File.Exists(videoPath))
            {
                AtualizarVideoFullscreen(videoPath);
                return;
            }

            string youtubeUrl = _trackRepo.GetTrackYouTubeUrl(trackId);
            if (string.IsNullOrWhiteSpace(youtubeUrl))
            {
                FecharMidiaFullscreen();
                MostrarVisualizadorPrincipal();
                return;
            }

            FecharVideoFullscreen(false);
            AtualizarYoutubeFullscreen(youtubeUrl);
        }

        private void AtualizarVideoFullscreen(string videoPath)
        {
            FecharYoutubeFullscreen(false);

            if (_videoPlayerWindow == null || _videoPlayerWindow.IsDisposed)
            {
                _videoPlayerWindow = new VideoPlayerForm();
                _videoPlayerWindow.CloseRequested += (s, e) => ExecutarNoUiThread(FecharVideoFullscreen);
                _videoPlayerWindow.EmergencyExitRequested += (s, e) => ExecutarNoUiThread(EncerrarProgramaEmSeguranca);
                _videoPlayerWindow.PlaybackReady += (s, e) =>
                {
                    ExecutarNoUiThread(() =>
                    {
                        if (_videoPlayerWindow == null || _videoPlayerWindow.IsDisposed) return;

                        _videoPlayerWindow.TopMost = false;
                        OcultarVisualizadorPrincipal();
                        GarantirJanelaVideoVisivel();
                        _videoPlayerWindow.WindowState = FormWindowState.Maximized;
                        _videoPlayerWindow.Activate();
                        MutarAudioPlayerPorMidiaExterna(true);
                    });
                };
                _videoPlayerWindow.PlaybackFailed += (s, mensagem) =>
                {
                    ExecutarNoUiThread(() =>
                    {
                        lblStatus.Text = mensagem + " O visualizador continua ativo.";
                        lblStatus.ForeColor = Color.Gold;
                        MostrarVisualizadorPrincipal();
                    });
                };
            }

            if (string.Equals(_videoPlayerWindow.CurrentVideoPath, videoPath, StringComparison.OrdinalIgnoreCase))
            {
                OcultarVisualizadorPrincipal();
                GarantirJanelaVideoVisivel();
                _videoPlayerWindow.Activate();
                if (_videoPlayerWindow.IsPlaybackReady)
                {
                    MutarAudioPlayerPorMidiaExterna(true);
                }
                return;
            }

            Rectangle boundsDestino = Screen.PrimaryScreen.Bounds;
            if (_visualizerWindow != null && !_visualizerWindow.IsDisposed)
            {
                boundsDestino = _visualizerWindow.Bounds;
            }

            _videoPlayerWindow.StartPosition = FormStartPosition.Manual;
            _videoPlayerWindow.SetPresentationBounds(boundsDestino);
            OcultarVisualizadorPrincipal();
            GarantirJanelaVideoVisivel();
            _videoPlayerWindow.WindowState = FormWindowState.Maximized;
            _videoPlayerWindow.Activate();
            MutarAudioPlayerPorMidiaExterna(false);
            _videoPlayerWindow.LoadVideo(videoPath);
        }

        private void AtualizarYoutubeFullscreen(string youtubeUrl)
        {
            FecharVideoFullscreen(false);

            if (_youtubePlayerWindow == null || _youtubePlayerWindow.IsDisposed)
            {
                _youtubePlayerWindow = new YouTubePlayerForm();
                _youtubePlayerWindow.CloseRequested += (s, e) => ExecutarNoUiThread(FecharYoutubeFullscreen);
                _youtubePlayerWindow.EmergencyExitRequested += (s, e) => ExecutarNoUiThread(EncerrarProgramaEmSeguranca);
                _youtubePlayerWindow.PlaybackReady += (s, e) =>
                {
                    ExecutarNoUiThread(() =>
                    {
                        if (_youtubePlayerWindow == null || _youtubePlayerWindow.IsDisposed) return;

                        _youtubePlayerWindow.TopMost = false;
                        OcultarVisualizadorPrincipal();
                        GarantirJanelaYoutubeVisivel();
                        _youtubePlayerWindow.WindowState = FormWindowState.Maximized;
                        _youtubePlayerWindow.Activate();
                        MutarAudioPlayerPorMidiaExterna(true);
                    });
                };
                _youtubePlayerWindow.PlaybackFailed += (s, mensagem) =>
                {
                    ExecutarNoUiThread(() =>
                    {
                        lblStatus.Text = mensagem + " O visualizador continua ativo.";
                        lblStatus.ForeColor = Color.Gold;
                        MostrarVisualizadorPrincipal();
                    });
                };
            }

            if (string.Equals(_youtubePlayerWindow.CurrentVideoUrl, youtubeUrl, StringComparison.OrdinalIgnoreCase))
            {
                OcultarVisualizadorPrincipal();
                GarantirJanelaYoutubeVisivel();
                _youtubePlayerWindow.Activate();
                if (_youtubePlayerWindow.IsPlaybackReady)
                {
                    MutarAudioPlayerPorMidiaExterna(true);
                }
                return;
            }

            Rectangle boundsDestino = Screen.PrimaryScreen.Bounds;
            if (_visualizerWindow != null && !_visualizerWindow.IsDisposed)
            {
                boundsDestino = _visualizerWindow.Bounds;
            }

            _youtubePlayerWindow.StartPosition = FormStartPosition.Manual;
            _youtubePlayerWindow.SetPresentationBounds(boundsDestino);
            OcultarVisualizadorPrincipal();
            GarantirJanelaYoutubeVisivel();
            _youtubePlayerWindow.WindowState = FormWindowState.Maximized;
            _youtubePlayerWindow.Activate();
            MutarAudioPlayerPorMidiaExterna(false);
            _youtubePlayerWindow.LoadVideo(youtubeUrl);
        }

        private void GarantirJanelaVideoVisivel()
        {
            if (_videoPlayerWindow == null || _videoPlayerWindow.IsDisposed) return;

            if (_videoPlayerWindow.Visible) return;

            _videoPlayerWindow.Show();
        }

        private void GarantirJanelaYoutubeVisivel()
        {
            if (_youtubePlayerWindow == null || _youtubePlayerWindow.IsDisposed) return;

            if (_youtubePlayerWindow.Visible) return;

            _youtubePlayerWindow.Show();
        }

        private void FecharVideoFullscreen()
        {
            FecharVideoFullscreen(true);
        }

        private void FecharVideoFullscreen(bool restaurarVisualizador)
        {
            if (_videoPlayerWindow != null && !_videoPlayerWindow.IsDisposed)
            {
                _videoPlayerWindow.StopVideo();
                _videoPlayerWindow.Close();
                _videoPlayerWindow.Dispose();
                _videoPlayerWindow = null;
            }

            MutarAudioPlayerPorMidiaExterna(false);
            if (restaurarVisualizador)
            {
                MostrarVisualizadorPrincipal();
            }
        }

        private void FecharYoutubeFullscreen()
        {
            FecharYoutubeFullscreen(true);
        }

        private void FecharYoutubeFullscreen(bool restaurarVisualizador)
        {
            if (_youtubePlayerWindow != null && !_youtubePlayerWindow.IsDisposed)
            {
                _youtubePlayerWindow.StopVideo();
                _youtubePlayerWindow.Close();
                _youtubePlayerWindow.Dispose();
                _youtubePlayerWindow = null;
            }

            MutarAudioPlayerPorMidiaExterna(false);
            if (restaurarVisualizador)
            {
                MostrarVisualizadorPrincipal();
            }
        }

        private void FecharMidiaFullscreen()
        {
            if (_fechandoMidiaFullscreen) return;

            _fechandoMidiaFullscreen = true;
            try
            {
                FecharVideoFullscreen(false);
                FecharYoutubeFullscreen(false);
                MostrarVisualizadorPrincipal();
            }
            finally
            {
                _fechandoMidiaFullscreen = false;
            }
        }

        private void EncerrarProgramaEmSeguranca()
        {
            if (_encerrandoAplicacaoPorSeguranca || IsDisposed) return;

            _encerrandoAplicacaoPorSeguranca = true;

            try
            {
                FecharVideoFullscreen(false);
                FecharYoutubeFullscreen(false);
                Close();
            }
            catch
            {
                _encerrandoAplicacaoPorSeguranca = false;
                throw;
            }
        }

        private void MutarAudioPlayerPorMidiaExterna(bool mutar)
        {
            if (!mutar)
            {
                bool videoAtivo = _videoPlayerWindow != null && !_videoPlayerWindow.IsDisposed && _videoPlayerWindow.Visible;
                bool youtubeAtivo = _youtubePlayerWindow != null && !_youtubePlayerWindow.IsDisposed && _youtubePlayerWindow.Visible;
                if (videoAtivo || youtubeAtivo) return;
            }

            if (_player == null) return;

            try
            {
                var field = typeof(AudioPlayerService).GetField("_volumeProvider", BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null) return;

                var volumeProvider = field.GetValue(_player);
                if (volumeProvider == null) return;

                var prop = volumeProvider.GetType().GetProperty("Volume");
                if (prop == null || !prop.CanWrite) return;

                float volume = mutar ? 0f : AppSettings.InitialVolume;
                if (!mutar && System.Diagnostics.Debugger.IsAttached)
                {
                    volume = AppSettings.InitialVolume * 0.02f;
                }

                prop.SetValue(volumeProvider, volume, null);
            }
            catch { }
        }

        private void OcultarVisualizadorPrincipal()
        {
            if (_visualizerWindow == null || _visualizerWindow.IsDisposed) return;
            if (!_visualizerWindow.Visible) return;

            _visualizerWindow.Hide();
        }

        private void MostrarVisualizadorPrincipal()
        {
            if (_visualizerWindow == null || _visualizerWindow.IsDisposed) return;
            if (_videoPlayerWindow != null && !_videoPlayerWindow.IsDisposed && _videoPlayerWindow.Visible) return;
            if (_youtubePlayerWindow != null && !_youtubePlayerWindow.IsDisposed && _youtubePlayerWindow.Visible) return;

            if (!_visualizerWindow.Visible)
            {
                _visualizerWindow.Show();
            }

            _visualizerWindow.BringToFront();
            _visualizerWindow.Activate();
        }

        private void ExecutarNoUiThread(Action action)
        {
            if (action == null || IsDisposed) return;

            if (InvokeRequired)
            {
                if (IsHandleCreated)
                {
                    BeginInvoke(new Action(() =>
                    {
                        try { action(); }
                        catch (Exception ex) { LogService.GravarErro("ExecutarNoUiThread", ex); }
                    }));
                }

                return;
            }

            try { action(); }
            catch (Exception ex) { LogService.GravarErro("ExecutarNoUiThread", ex); }
        }

        private void EncaminharFftMargaridas(float[] data)
        {
            VisualizacaoMargaridasControl margaridas = visualizacaoMargaridas;
            if (margaridas == null || margaridas.IsDisposed || IsDisposed || !IsHandleCreated)
                return;

            margaridas.RegistrarFftRecebido();
            bool agendarAtualizacao = false;
            lock (_margaridasFftLock)
            {
                _ultimoFftMargaridas = data;
                if (!_atualizacaoMargaridasAgendada)
                {
                    _atualizacaoMargaridasAgendada = true;
                    agendarAtualizacao = true;
                }
            }

            if (agendarAtualizacao)
                ExecutarNoControleQuandoPronto(this, ProcessarFftMargaridasPendente);
        }

        private void ProcessarFftMargaridasPendente()
        {
            float[] data;
            lock (_margaridasFftLock)
            {
                data = _ultimoFftMargaridas;
                _ultimoFftMargaridas = null;
                _atualizacaoMargaridasAgendada = false;
            }

            VisualizacaoMargaridasControl margaridas = visualizacaoMargaridas;
            if (data == null || !_visualizacaoMargaridasAtiva || margaridas == null || margaridas.IsDisposed)
                return;

            margaridas.RegistrarFftEncaminhado();
            margaridas.UpdateData(data);
        }
        private static void ExecutarNoControleQuandoPronto(Control control, Action action)
        {
            if (control == null || control.IsDisposed || action == null) return;

            if (control.InvokeRequired)
            {
                if (control.IsHandleCreated)
                {
                    control.BeginInvoke(new Action(() =>
                    {
                        try { action(); }
                        catch (Exception ex) { LogService.GravarErro("ExecutarNoControleQuandoPronto", ex); }
                    }));
                }

                return;
            }

            try { action(); }
            catch (Exception ex) { LogService.GravarErro("ExecutarNoControleQuandoPronto", ex); }
        }

        private void LoadPlaylistsLateral(bool filtrarAtual = false)
        {
            try
            {
                CarregandoListas = true;
                _clbPlaylistsLateral.Items.Clear();

                // Agora o _progRepo jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ tem o mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©todo!
                var listas = _progRepo.ObterTodasAsPlaylists();

                foreach (var p in listas)
                {
                    // Se filtrarAtual for true, nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o mostra a lista que estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ tocando agora
                    if (filtrarAtual && p.Id == _currentPlaylistId)
                        continue;

                    _clbPlaylistsLateral.Items.Add(p);
                }
            }
            catch (Exception ex)
            {
                LogService.GravarErro("Erro ao carregar playlists lateral", ex);
            }
            finally
            {
                CarregandoListas = false;
            }
        }

        private void AbrirPasta()
        {
            // 1. Verifica se hÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ uma mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica selecionada na lista
            if (lvTracks.SelectedIndices.Count == 0) return;

            // 2. Identifica a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica
            int index = lvTracks.SelectedIndices[0];
            var track = _allTracks[index];

            // 3. Verifica se o caminho do arquivo ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© vÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡lido e existe
            if (!string.IsNullOrEmpty(track.FilePath) && System.IO.File.Exists(track.FilePath))
            {
                try
                {
                    // O comando "explorer.exe /select, [caminho]" abre a pasta 
                    // e jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ deixa o arquivo realÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ado/selecionado para o usuÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡rio.
                    string argumento = $"/select, \"{track.FilePath}\"";
                    System.Diagnostics.Process.Start("explorer.exe", argumento);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Não foi possível abrir a pasta: {ex.Message}", "Erro");
                }
            }
            else
            {
                MessageBox.Show("O arquivo da música não foi encontrado no local registrado.", "Arquivo Ausente");
            }
        }

        private void CopiarCaminhoMusicaSelecionada()
        {
            var track = ObterTrackSelecionada();
            if (track == null || string.IsNullOrWhiteSpace(track.FilePath))
            {
                return;
            }

            try
            {
                Clipboard.SetText(track.FilePath);
            }
            catch (Exception ex)
            {
                LogService.GravarErro("CopiarCaminhoMusicaSelecionada", ex);
            }
        }

        private void PularMusicaAtualPorPageDown()
        {
            var track = _player?.CurrentTrack;
            if (track == null)
            {
                Debug.WriteLine("[ATALHO] PageDown sem CurrentTrack");
                return;
            }

            Debug.WriteLine($"[ATALHO] PageDown pular trackId={track.Id} titulo={track.Title}");
            IncrementarPularTrack(track);
            _tracksComPularAlteradoNaSessao.Add(track.Id);
            CancelarRetornoAEscolherAposScan();
            _marcarMusicaAnteriorNaTroca = true;
            lvTracks.Invalidate();
            _player.Next();
        }
        private void TocaMenos()
        {
            CancelarRetornoAEscolherAposScan();
            if (lvTracks.SelectedIndices.Count == 0) return;

            int index = lvTracks.SelectedIndices[0];
            var track = _allTracks[index];

            IncrementarPularTrack(track);
            if (track != null)
            {
                _tracksComPularAlteradoNaSessao.Add(track.Id);
            }

            lblStatus.Text = $"Penalidade aplicada: {track.Title} tocará menos.";
            lblStatus.ForeColor = Color.Orange;

            lvTracks.Refresh();
        }

        private void IncrementarPularTrack(Track track)
        {
            if (track == null || track.Id <= 0)
            {
                return;
            }

            try
            {
                int pularAtualizado = _trackRepo.IncrementarPular(track.Id);

                foreach (var item in _allTracks.Where(t => t.Id == track.Id))
                {
                    item.Pular = pularAtualizado;
                    Debug.WriteLine($"[PERSIST] AtualizouMemoriaPular trackId={track.Id} valor={pularAtualizado}");
                }

                if (_player?.CurrentTrack != null && _player.CurrentTrack.Id == track.Id)
                {
                    _player.CurrentTrack.Pular = pularAtualizado;
                    Debug.WriteLine($"[PERSIST] AtualizouCurrentTrackPular trackId={track.Id} valor={pularAtualizado}");
                }

                track.Pular = pularAtualizado;
                lvTracks.Invalidate();
            }
            catch (Exception ex)
            {
                LogService.GravarErro("IncrementarPularTrack", ex);
            }
        }

        private void Player_TrackVezAtualizada(int trackId, int novaVez)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(() => Player_TrackVezAtualizada(trackId, novaVez)));
                }
                catch (InvalidOperationException)
                {
                    // A janela pode estar fechando enquanto o evento chega.
                }
                return;
            }

            var trackInicio = _allTracks.FirstOrDefault(t => t != null && t.Id == trackId);
            if (trackInicio != null)
            {
                Debug.WriteLine($"[HIST/ULTIMA] START trackId={trackId} lastPlayed={(trackInicio.LastPlayedAt.HasValue ? trackInicio.LastPlayedAt.Value.ToString("yyyy-MM-dd HH:mm:ss") : "NULL")} ultimaConclusaoAntes={(trackInicio.UltimaConclusaoEm.HasValue ? trackInicio.UltimaConclusaoEm.Value.ToString("yyyy-MM-dd HH:mm:ss") : "NULL")}");
            }
            foreach (var item in _allTracks.Where(t => t != null && t.Id == trackId))
            {
                item.Vez = novaVez;
            }

            if (_player != null && _player.CurrentTrack != null && _player.CurrentTrack.Id == trackId)
            {
                _player.CurrentTrack.Vez = novaVez;
            }

            if (_musicaAnterior != null && _musicaAnterior.Id == trackId)
            {
                _musicaAnterior.Vez = novaVez;
            }

            Debug.WriteLine($"[PERSIST UI] VezAtualizada trackId={trackId} novaVez={novaVez}");
            if (lvTracks != null && !lvTracks.IsDisposed)
            {
                lvTracks.Invalidate();
            }
        }

        private void Player_TrackHistoricoRegistrado(int trackId, DateTime dataConclusao)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(() => Player_TrackHistoricoRegistrado(trackId, dataConclusao)));
                }
                catch (InvalidOperationException)
                {
                    // A janela pode estar fechando enquanto o evento chega.
                }
                return;
            }

            Debug.WriteLine($"[HIST/ULTIMA] REGISTRADA trackId={trackId} dataConclusao={dataConclusao:yyyy-MM-dd HH:mm:ss}");

            foreach (var item in _allTracks.Where(t => t != null && t.Id == trackId))
            {
                item.UltimaConclusaoEm = dataConclusao;
            }

            if (_player != null && _player.CurrentTrack != null && _player.CurrentTrack.Id == trackId)
            {
                _player.CurrentTrack.UltimaConclusaoEm = dataConclusao;
            }

            if (lvTracks != null && !lvTracks.IsDisposed)
            {
                lvTracks.Invalidate();
            }
        }

        private void TratarMudancaDeFaixa(Track track)
        {
            if (track == null) return;

            ExecutarNoUiThread(() =>
            {
                AtualizarTextoBotaoPlay();
                _mostrarTempoRestante = false;
                _ultimaTrocaRelogio = DateTime.MinValue; // Reseta a trava para a nova mÃƒÂºsica

                if (_listaTemporariaPaisAtiva)
                {
                    if (_musicaAnterior != null && _musicaAnterior.Id != track.Id)
                        LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=ProximaMusica TrackId={track.Id}");
                    _trackTotalSeconds = track.Duration.TotalSeconds;
                    _trackCutIni = track.CutIni > 0 ? track.CutIni : 0;
                    _trackCutFim = track.CutFim > 0 ? track.CutFim : 0;
                    _musicaAnterior = track;
                    lblStatus.Text = $"Tocando: {track.Title} - {track.BandName}";
                    lblStatus.ForeColor = Color.LightGreen;
                    AtualizarCaptionJanela(track);
                    AtualizarAppBarStatus();
                    if (modernSeekBar1 != null)
                    {
                        modernSeekBar1.Visible = true;
                        modernSeekBar1.Invalidate();
                    }
                    InicializarSpectrumSeNecessario();
                    if (visualizacaoFutebo != null && !visualizacaoFutebo.IsDisposed)
                        ExecutarNoControleQuandoPronto(visualizacaoFutebo, () => visualizacaoFutebo.NovaMusica(track.Id));
                    return;
                }

                // --- NOVO: Captura dados para o visual da barra ---
                _trackTotalSeconds = track.Duration.TotalSeconds;
                _trackCutIni = track.CutIni > 0 ? track.CutIni : 0;
                _trackCutFim = track.CutFim > 0 ? track.CutFim : 0;
                int? trackAnteriorConcluido = _trackFinalizadaNaturalmenteId;
                bool veioDeFimNaturalAEscolher = _fimNaturalNaListaAEscolher && trackAnteriorConcluido.HasValue;

                // 1. LIMPEZA E LÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã…â€œGICA DA MÃƒÆ’Ã†â€™Ãƒâ€¦Ã‚Â¡SICA ANTERIOR (RepositÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³rio / AEscolher)
                if (_musicaAnterior != null)
                {
                    bool deveMarcarComoTocada = _marcarMusicaAnteriorNaTroca
                        || _trackFinalizadaNaturalmenteId == _musicaAnterior.Id;

                    if (deveMarcarComoTocada)
                    {
                        // O AudioPlayerService jÃƒÂ¡ gravou e notificarÃƒÂ¡ o valor real de Vez.
                    }

                    bool removeuDaListaDepoisDeTocar = false;
                    bool fimNaturalDaMusicaAnterior = _trackFinalizadaNaturalmenteId == _musicaAnterior.Id;
                    if (fimNaturalDaMusicaAnterior)
                    {
                        bool removeuDaLista = RemoverMusicaMarcadaDepoisDeTocar(_musicaAnterior, track);
                        bool apagouDepoisDeTocar = ApagarMusicaMarcadaDepoisDeTocar(_musicaAnterior, track);
                        removeuDaListaDepoisDeTocar = removeuDaLista || apagouDepoisDeTocar;
                        _trackFinalizadaNaturalmenteId = null;
                    }

                    _marcarMusicaAnteriorNaTroca = false;

                    if (!removeuDaListaDepoisDeTocar && fimNaturalDaMusicaAnterior &&
                        (_fimNaturalNaListaAEscolher || ListaAtualEhAEscolher()))
                    {
                        int qtdAntes = _allTracks.Count;
                        ValidarPermanenciaNaListaAEscolher(_musicaAnterior, true);

                        if (_allTracks.Count < qtdAntes)
                        {
                            int novoIndiceReal = _allTracks.FindIndex(t => t.Id == track.Id);
                            if (novoIndiceReal >= 0)
                            {
                                _player.AtualizarIndiceAposRemocao(novoIndiceReal);
                            }
                        }
                    }
                }

                _musicaAnterior = track;
                if (veioDeFimNaturalAEscolher)
                    Debug.WriteLine($"[AE-FIM-NATURAL] Evento=Resultado PlaylistAtualId={_currentPlaylistId} TrackAnteriorId={trackAnteriorConcluido} TrackExecutado={track.Id} CurrentIndex={_player?.CurrentIndex ?? -1}");

                // 2. ATUALIZAÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¡ÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¢ES VISUAIS DA INTERFACE PRINCIPAL
                lblStatus.Text = $"Tocando: {track.Title} - {track.BandName}";
                lblStatus.ForeColor = Color.LightGreen;
                AtualizarCaptionJanela(track);
                AtualizarAppBarStatus();

                if (modernSeekBar1 != null)
                {
                    modernSeekBar1.Visible = true;
                    modernSeekBar1.Invalidate(); // ForÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§a a barra a se repintar com as zonas douradas
                }

                InicializarSpectrumSeNecessario();
                if (visualizacaoFutebo != null && !visualizacaoFutebo.IsDisposed)
                    ExecutarNoControleQuandoPronto(visualizacaoFutebo, () => visualizacaoFutebo.NovaMusica(track.Id));

                // ROTAÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¡ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O AUTOMÃƒÆ’Ã†â€™Ãƒâ€šÃ‚ÂTICA DE VISUALIZAÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¡ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O
                if (_visualizerWindow != null && !_visualizerWindow.IsDisposed && _visualizerWindow.Visible)
                {
                    AbrirVisualizador(_currentVisualizerIndex + 1);
                }

                // 3. PERSISTÃƒÆ’Ã†â€™Ãƒâ€¦Ã‚Â NCIA
                AtualizarMidiaFullscreen(track.Id);
                try
                {
                    _iniService.Write("Playback", "LastTrackId", track.Id.ToString());
                }
                catch { }

                // 4. ATUALIZAÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¡ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O DA GRID (ListView) E PAINEL LATERAL
                if (lvTracks != null && _allTracks.Count > 0)
                {
                    int index = _allTracks.FindIndex(t => t.Id == track.Id);
                    if (index >= 0)
                    {
                        if (!_bloquearScrollParaMusicaRestauradaNaAbertura &&
                            !_ignorarAutoScrollMusicaAtualNaPrimeiraAtivacao)
                        {
                            lvTracks.SelectedIndices.Clear();
                            lvTracks.SelectedIndices.Add(index);
                            GarantirMusicaVisivelNaGrid(index);
                        }
                        else
                        {
                            Debug.WriteLine("[RESUME] Scroll para musica restaurada bloqueado");
                        }

                        AtualizarPainelLateral(track);
                        lvTracks.Refresh();
                    }
                }
            });
        }

        private void AtualizarCaptionJanela(Track track = null)
        {
            string tituloBase = $"XP3 Player v{_versaoPrograma}";
            Text = track == null ? tituloBase : $"{track.Title} - {tituloBase}";
        }

        private void TratarErroReproducao(Track track, string mensagem)
        {
            ExecutarNoUiThread(() =>
            {
                AtualizarTextoBotaoPlay();
                lblStatus.ForeColor = Color.Salmon;
                lblStatus.Text = mensagem;
                _trackComErroAtual = track;

                lvTracks.SelectedIndices.Clear();
                lvTracks.Refresh();

                // NOVO: Dispara a varredura a partir da prÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³xima mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica
                int indexAtual = _allTracks.IndexOf(track);
                if (indexAtual != -1)
                {
                    IniciarVarreduraDeErros(indexAtual);
                }
            });
        }

        private async void IniciarVarreduraDeErros(int startIndex)
        {
            List<Track> tracksComErro = new List<Track>();
            int totalVerificado = 0;
            // Vamos verificar um limite razoÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡vel de mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsicas ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â  frente
            int limiteBusca = 10000;

            lblStatus.ForeColor = Color.Yellow;
            lblStatus.Text = "Verificando integridade das próximas músicas...";

            for (int i = startIndex; i < _allTracks.Count && totalVerificado < limiteBusca; i++)
            {
                var track = _allTracks[i];
                totalVerificado++;

                lblStatus.Text = $"Procurando erros... ({tracksComErro.Count} encontrados)";

                // CRITÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â°RIOS DE ERRO:
                // 1. Arquivo nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o existe no HD
                // 2. OU o tempo estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ zerado (indica que o scanner nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o conseguiu ler o arquivo)
                // 3. OU o mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©todo ArquivoEhValido falhou
                bool arquivoExiste = File.Exists(track.FilePath);
                bool tempoZerado = track.Duration.TotalSeconds <= 0;

                if (!arquivoExiste || tempoZerado || !ArquivoEhValido(track.FilePath))
                {
                    // Se cair aqui, ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica invÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡lida
                    if (!tracksComErro.Contains(track))
                        tracksComErro.Add(track);
                }
                else
                {
                    // ENCONTROU UMA MÃƒÆ’Ã†â€™Ãƒâ€¦Ã‚Â¡SICA BOA!
                    // Aqui paramos de procurar, pois achamos onde o player pode continuar tocando.
                    break;
                }

                await Task.Delay(30); // Delay para nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o travar a UI
            }

            // 3. Pergunta se deseja apagar
            if (tracksComErro.Count > 0)
            {
                // ForÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§amos o Refresh para o [ APAGAR ] aparecer em todas as invÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡lidas na grid
                _trackComErroAtual = tracksComErro[0]; // Para fins visuais
                lvTracks.Refresh();

                var result = MessageBox.Show(
                    $"Foram encontradas {tracksComErro.Count} músicas inválidas em sequência.\n\n" +
                    "Deseja removê-las definitivamente da biblioteca e do disco?",
                    "Limpeza Automática",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning);

                if (result == DialogResult.Yes)
                {
                    ExecutarExclusaoEmMassa(tracksComErro);
                }
                else
                {
                    lblStatus.Text = "Músicas inválidas mantidas na lista.";
                }
            }
            else
            {
                lblStatus.Text = "Nenhuma outra música inválida encontrada em sequência.";
            }
        }

        private void ExecutarExclusaoEmMassa(List<Track> listaParaApagar)
        {
            int apagadasDisco = 0;

            foreach (var track in listaParaApagar)
            {
                // Apaga do Disco
                try
                {
                    if (File.Exists(track.FilePath))
                    {
                        File.Delete(track.FilePath);
                        apagadasDisco++;
                    }
                }
                catch { /* Arquivo bloqueado ou jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ inexistente */ }

                // Apaga do Banco
                _trackRepo.RemoverMusicaDefinitivamente(track.Id);

                // Remove da MemÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³ria
                _allTracks.Remove(track);
            }

            // Atualiza Interface
            SincronizarVirtualListSize("AtualizacaoGrid");
            lvTracks.Refresh();
            lblTrackCount.Text = $"{_allTracks.Count} músicas";

            lblStatus.ForeColor = Color.Cyan;
            lblStatus.Text = $"Resumo: {listaParaApagar.Count} removidas da lista ({apagadasDisco} do disco).";
        }

        private void ConstruirPainelLateral()
        {
            // 1. O Painel Principal
            _pnlLateral = new Panel();
            _pnlLateral.Parent = this;
            _pnlLateral.Dock = DockStyle.Right;
            _pnlLateral.Width = 270;
            _pnlLateral.BackColor = Color.FromArgb(45, 45, 48);
            _pnlLateral.Padding = new Padding(0);

            // --- NOVO: Label de TÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â­tulo / Status de SeleÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o ---
            _lblTituloLateral = new Label();
            _lblTituloLateral.Parent = _pnlLateral;
            _lblTituloLateral.Dock = DockStyle.Top;
            _lblTituloLateral.Height = 40;
            _lblTituloLateral.Text = "Playlists";
            _lblTituloLateral.ForeColor = Color.White;
            _lblTituloLateral.TextAlign = ContentAlignment.MiddleCenter;
            _lblTituloLateral.Font = new Font("Segoe UI", 12f, FontStyle.Bold);

            // 2. Painel de BotÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes (Fica no rodapÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©)
            _pnlBotoesLateral = new Panel();
            _pnlBotoesLateral.Parent = _pnlLateral;
            _pnlBotoesLateral.Dock = DockStyle.Bottom;
            _pnlBotoesLateral.Height = 160;
            _pnlBotoesLateral.BackColor = Color.Transparent;
            _pnlBotoesLateral.Padding = new Padding(10);

            // BotÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes
            _btnCopiarLat = CriarBotaoLateral("Copiar", Color.Gray);
            _btnCopiarLat.Enabled = false;
            _btnCopiarLat.Parent = _pnlBotoesLateral;
            _btnCopiarLat.Click += (s, e) => SalvarEdicaoLateral("COPIAR");

            _btnMoverLat = CriarBotaoLateral("Mover", Color.LightBlue);
            _btnMoverLat.Parent = _pnlBotoesLateral;
            _btnMoverLat.Click += (s, e) => SalvarEdicaoLateral("MOVER");

            _btnExcluirLat = CriarBotaoLateral("Excluir", Color.Salmon);
            _btnExcluirLat.Parent = _pnlBotoesLateral;
            _btnExcluirLat.Click += BtnExcluirLat_Click;

            // 3. A Lista de Checkbox Customizada (Preenche o centro)
            _clbPlaylistsLateral = new PlaylistSidebarListBox();
            _clbPlaylistsLateral.Parent = _pnlLateral;
            _clbPlaylistsLateral.Dock = DockStyle.Fill;

            _clbPlaylistsLateral.CheckBoxSize = 20;
            _clbPlaylistsLateral.ItemHeight = 36;

            // ConfiguraÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes Visuais
            _clbPlaylistsLateral.DisplayMember = "Name";
            _clbPlaylistsLateral.Font = new Font("Segoe UI", FONTE_NORMAL_LATERAL, FontStyle.Regular);
            _clbPlaylistsLateral.IntegralHeight = false;
            _clbPlaylistsLateral.ScrollAlwaysVisible = true;

            // --- EVENTOS ATUALIZADOS ---

            // Clique do Mouse (MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©todo Separado)
            _clbPlaylistsLateral.MouseDown += _clbPlaylistsLateral_MouseDown;
            _clbPlaylistsLateral.MouseClick += _clbPlaylistsLateral_MouseClick;
            _clbPlaylistsLateral.KeyPress += _clbPlaylistsLateral_KeyPress;

            // Tecla EspaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§o e ESC
            _clbPlaylistsLateral.KeyDown += (s, e) =>
            {
                // Se apertar ESC e estivermos escolhendo banda, cancela
                if (e.KeyCode == Keys.Escape && _modoTrocaBandaAtivo)
                {
                    CancelarTrocaBanda();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                // Se apertar ESC e estivermos escolhendo lista, cancela
                else if (e.KeyCode == Keys.Escape && _modoEscolhendoProximaLista)
                {
                    CancelarSelecaoAgendada();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape && _modoMesclagemPlaylistsAtivo)
                {
                    CancelarMesclagemPlaylists();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Enter && _modoMesclagemPlaylistsAtivo)
                {
                    ConfirmarMesclagemPlaylists();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Space && !_modoTrocaBandaAtivo && !_modoMesclagemPlaylistsAtivo && !_painelLateralMostrandoBandas)
                {
                    int index = _clbPlaylistsLateral.SelectedIndex;
                    if (index != -1)
                    {
                        bool novoEstado = !_clbPlaylistsLateral.GetItemChecked(index);
                        _clbPlaylistsLateral.SetItemChecked(index, novoEstado);
                        HabilitarBotaoCopiar();

                        e.Handled = true;
                        e.SuppressKeyPress = true;
                    }
                }
                else if (_painelLateralMostrandoBandas && e.KeyCode == Keys.Back)
                {
                    ProcessarTeclaBuscaIncrementalBandas(e.KeyCode);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (_painelLateralMostrandoBandas && e.KeyCode == Keys.Escape)
                {
                    _buscaIncrementalBandas = string.Empty;
                    _dataUltimaTeclaBuscaBandas = DateTime.MinValue;
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };

            // Duplo Clique (Decide se CARREGA AGORA ou AGENDA PARA DEPOIS)
            _clbPlaylistsLateral.MouseDoubleClick += (s, e) =>
            {
                int index = _clbPlaylistsLateral.IndexFromPoint(e.Location);
                if (index != ListBox.NoMatches)
                {
                    var item = _clbPlaylistsLateral.Items[index];
                    if (_modoTrocaBandaAtivo && item is Band banda)
                    {
                        ConfirmarTrocaBanda(banda);
                    }
                    else if (_painelLateralMostrandoBandas && item is Band bandaBrowse)
                    {
                        CarregarBandaParaTocar(bandaBrowse);
                    }
                    else if (_modoMesclagemPlaylistsAtivo)
                    {
                        return;
                    }
                    else if (item is Playlist p)
                    {
                        if (_modoEscolhendoProximaLista)
                        {
                            // LÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³gica "MudarLista" do VB6
                            _proximaListaPendenteId = p.Id;

                            // Feedback visual no seu Label de status principal
                            lblStatus.Text = "PRÓXIMA LISTA AGENDADA: " + p.Name;
                            lblStatus.ForeColor = Color.Gold;

                            // Volta o painel lateral ao estado normal
                            CancelarSelecaoAgendada();
                        }
                        else
                        {
                            // Comportamento normal de troca imediata
                            CarregarPlaylistParaTocar(p);
                        }
                    }
                }
            };

            // Z-Order (Ordem de empilhamento)
            _lblTituloLateral.BringToFront();
            _pnlBotoesLateral.BringToFront();
            _clbPlaylistsLateral.BringToFront();
            _pnlLateral.BringToFront();
        }

        private void ConfigurarMenuPlaylistLateral()
        {
            _menuPlaylistLateral = new ContextMenuStrip();

            var itemEditar = new ToolStripMenuItem("Editar");
            _itemRenomearPlaylist = new ToolStripMenuItem("Renomear");
            var itemApagar = new ToolStripMenuItem("Apagar");
            var itemMesclar = new ToolStripMenuItem("Mesclar");
            var itemMudarAoTerminar = new ToolStripMenuItem("Mudar ao terminar");

            itemEditar.Click += (s, e) => EditarPlaylistLateral();
            _itemRenomearPlaylist.Click += (s, e) => RenomearPlaylistLateral();
            itemApagar.Click += (s, e) => ApagarPlaylistLateral();
            itemMesclar.Click += (s, e) => EntrarModoMesclarPlaylists();
            itemMudarAoTerminar.Click += (s, e) => AgendarPlaylistDoContextoParaDepois();

            _menuPlaylistLateral.Items.Add(itemEditar);
            _menuPlaylistLateral.Items.Add(_itemRenomearPlaylist);
            _menuPlaylistLateral.Items.Add(itemApagar);
            _menuPlaylistLateral.Items.Add(itemMesclar);
            _menuPlaylistLateral.Items.Add(new ToolStripSeparator());
            _menuPlaylistLateral.Items.Add(itemMudarAoTerminar);
        }

        private void ConfigurarMenuBandasLateral()
        {
            _menuBandasLateral = new ContextMenuStrip();

            var itemIndicarPais = new ToolStripMenuItem("Indicar país");
            itemIndicarPais.Click += (s, e) =>
            {
                if (_bandaContextoLateral == null)
                {
                    return;
                }

                using (var form = new BandaPaisForm(_bandaContextoLateral, _trackRepo))
                {
                    if (form.ShowDialog(this) != DialogResult.OK)
                    {
                        return;
                    }
                }

                LoadBandasLateral();
                if (lvTracks != null)
                {
                    lvTracks.Invalidate();
                }

                if (_allTracks != null && _allTracks.Count > 0)
                {
                    lvTracks.Refresh();
                }
            };

            _menuBandasLateral.Items.Add(itemIndicarPais);
        }

        private void _clbPlaylistsLateral_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;

            if (_painelLateralMostrandoBandas)
            {
                int bandaIndex = _clbPlaylistsLateral.IndexFromPoint(e.Location);
                if (bandaIndex == ListBox.NoMatches) return;
                if (!(_clbPlaylistsLateral.Items[bandaIndex] is Band banda)) return;

                _bandaContextoLateral = banda;
                _clbPlaylistsLateral.SelectedIndex = bandaIndex;
                _menuBandasLateral.Show(_clbPlaylistsLateral, e.Location);
                return;
            }

            if (_modoTrocaBandaAtivo || _modoEscolhendoProximaLista || _modoMesclagemPlaylistsAtivo) return;

            int index = _clbPlaylistsLateral.IndexFromPoint(e.Location);
            if (index == ListBox.NoMatches) return;

            if (!(_clbPlaylistsLateral.Items[index] is Playlist playlist)) return;

            _playlistContextoLateral = playlist;
            _clbPlaylistsLateral.SelectedIndex = index;
            _itemRenomearPlaylist.Enabled = !EhPlaylistAEscolher(playlist.Name);
            _menuPlaylistLateral.Show(_clbPlaylistsLateral, e.Location);
        }

        private void RenomearPlaylistLateral()
        {
            if (_playlistContextoLateral == null || _painelLateralMostrandoBandas)
            {
                return;
            }

            Playlist playlist = _playlistContextoLateral;
            string nomeAtual = playlist.Name ?? string.Empty;
            string novoNome = SolicitarNovoNomePlaylist(nomeAtual, playlist.Id);
            if (novoNome == null)
            {
                return;
            }

            if (string.Equals(novoNome, nomeAtual, StringComparison.Ordinal))
            {
                return;
            }

            bool eraListaAtual = playlist.Id == _currentPlaylistId;

            try
            {
                if (!_trackRepo.RenamePlaylist(playlist.Id, novoNome))
                {
                    MessageBox.Show(this, "N\u00e3o foi poss\u00edvel renomear a lista.", "Renomear lista", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }
            catch (Exception ex)
            {
                LogService.GravarErro("RenomearPlaylistLateral", ex);
                MessageBox.Show(this, "N\u00e3o foi poss\u00edvel renomear a lista.", "Renomear lista", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            playlist.Name = novoNome;

            if (eraListaAtual && lblPlaylistTitle != null)
            {
                lblPlaylistTitle.Text = novoNome.ToUpper();
            }

            RecarregarPainelLateralAposOperacaoLista();
            SelecionarPlaylistLateralPorId(playlist.Id);
            AtualizarIndicadorProximaProgramacao();

            lblStatus.Text = $"Lista '{nomeAtual}' renomeada para '{novoNome}'.";
            lblStatus.ForeColor = Color.LightGreen;
        }

        private string SolicitarNovoNomePlaylist(string nomeAtual, int playlistId)
        {
            using (var form = new Form())
            {
                form.Text = "Renomear lista";
                form.FormBorderStyle = FormBorderStyle.FixedDialog;
                form.StartPosition = FormStartPosition.CenterParent;
                form.MaximizeBox = false;
                form.MinimizeBox = false;
                form.ShowInTaskbar = false;
                form.ClientSize = new Size(360, 126);

                var lblNome = new Label
                {
                    AutoSize = true,
                    Location = new Point(16, 16),
                    Text = "Nome:"
                };

                var txtNome = new TextBox
                {
                    Location = new Point(16, 40),
                    Size = new Size(328, 22),
                    Text = nomeAtual ?? string.Empty
                };

                var btnOk = new Button
                {
                    Text = "OK",
                    Location = new Point(178, 82),
                    Size = new Size(80, 28)
                };

                var btnCancelar = new Button
                {
                    Text = "Cancelar",
                    DialogResult = DialogResult.Cancel,
                    Location = new Point(264, 82),
                    Size = new Size(80, 28)
                };

                btnOk.Click += (s, e) =>
                {
                    string novoNome = (txtNome.Text ?? string.Empty).Trim();

                    if (string.IsNullOrWhiteSpace(novoNome))
                    {
                        MessageBox.Show(form, "Informe o nome da lista.", "Renomear lista", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        txtNome.Focus();
                        return;
                    }

                    if (EhPlaylistAEscolher(novoNome))
                    {
                        MessageBox.Show(form, "Esse nome \u00e9 reservado pelo XP3.", "Renomear lista", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        txtNome.Focus();
                        return;
                    }

                    if (_trackRepo.PlaylistNameExists(novoNome, playlistId))
                    {
                        MessageBox.Show(form, "J\u00e1 existe uma lista com esse nome.", "Renomear lista", MessageBoxButtons.OK, MessageBoxIcon.Information);
                        txtNome.Focus();
                        return;
                    }

                    form.Tag = novoNome;
                    form.DialogResult = DialogResult.OK;
                };

                form.Controls.Add(lblNome);
                form.Controls.Add(txtNome);
                form.Controls.Add(btnOk);
                form.Controls.Add(btnCancelar);
                form.AcceptButton = btnOk;
                form.CancelButton = btnCancelar;
                form.Shown += (s, e) =>
                {
                    txtNome.Focus();
                    txtNome.SelectAll();
                };

                return form.ShowDialog(this) == DialogResult.OK
                    ? form.Tag as string
                    : null;
            }
        }

        private void SelecionarPlaylistLateralPorId(int playlistId)
        {
            for (int i = 0; i < _clbPlaylistsLateral.Items.Count; i++)
            {
                if (_clbPlaylistsLateral.Items[i] is Playlist playlist && playlist.Id == playlistId)
                {
                    _clbPlaylistsLateral.SelectedIndex = i;
                    return;
                }
            }
        }

        private void EditarPlaylistLateral()
        {
            if (_playlistContextoLateral == null) return;
            string nomePlaylist = _playlistContextoLateral.Name;

            var allTracks = _trackRepo.GetAllTracksForPlaylistEditor();
            var trackIds = _trackRepo.GetTrackIdsByPlaylist(_playlistContextoLateral.Id);

            using (var frm = new PlaylistEditorForm(_playlistContextoLateral.Name, allTracks, trackIds))
            {
                if (frm.ShowDialog(this) != DialogResult.OK) return;

                _trackRepo.ReplaceTracksInPlaylist(_playlistContextoLateral.Id, frm.SelectedTrackIds);
            }

            if (_playlistContextoLateral.Id == _currentPlaylistId)
            {
                LoadPlaylist(_currentPlaylistId);
            }

            RecarregarPainelLateralAposOperacaoLista();
            lblStatus.Text = $"Lista '{nomePlaylist}' atualizada.";
            lblStatus.ForeColor = Color.LightGreen;
        }

        private void ApagarPlaylistLateral()
        {
            if (_playlistContextoLateral == null) return;
            string nomePlaylist = _playlistContextoLateral.Name;

            var resposta = MessageBox.Show(
                $"Deseja apagar a lista '{nomePlaylist}'?",
                "Confirmar Exclusão",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (resposta != DialogResult.Yes) return;

            bool eraListaAtual = _playlistContextoLateral.Id == _currentPlaylistId;
            _trackRepo.DeletePlaylist(_playlistContextoLateral.Id);

            if (eraListaAtual)
            {
                var playlistsRestantes = _trackRepo.GetAllPlaylists();
                if (playlistsRestantes.Count == 0)
                {
                    int idAEscolher = _trackRepo.GetOrCreatePlaylist("AEscolher");
                    _currentPlaylistId = idAEscolher;
                }
                else
                {
                    _currentPlaylistId = playlistsRestantes[0].Id;
                }

                _iniService.Write("Player", "LastPlaylistId", _currentPlaylistId.ToString());
                LoadPlaylist(_currentPlaylistId);

                if (_player != null && _allTracks.Count > 0)
                {
                    _player.PlayAutomatico(0);
                }
            }

            RecarregarPainelLateralAposOperacaoLista();
            lblStatus.Text = $"Lista '{nomePlaylist}' apagada.";
            lblStatus.ForeColor = Color.Orange;
        }

        private void EntrarModoMesclarPlaylists()
        {
            if (_playlistContextoLateral == null) return;

            _modoMesclagemPlaylistsAtivo = true;
            _clbPlaylistsLateral.ShowCheckboxes = true;
            _clbPlaylistsLateral.HighlightIndex = -1;
            _clbPlaylistsLateral.DisplayMember = "Name";
            _clbPlaylistsLateral.BackColor = Color.FromArgb(40, 40, 30);
            _clbPlaylistsLateral.Items.Clear();
            _clbPlaylistsLateral.ClearChecked();

            var playlists = _trackRepo.GetAllPlaylists().OrderBy(p => p.Name).ToList();
            int indexSelecionado = -1;

            for (int i = 0; i < playlists.Count; i++)
            {
                int index = _clbPlaylistsLateral.Items.Add(playlists[i]);
                bool marcar = playlists[i].Id == _playlistContextoLateral.Id;
                _clbPlaylistsLateral.SetItemChecked(index, marcar);
                if (marcar) indexSelecionado = index;
            }

            _lblTituloLateral.Text = "MESCLAR LISTAS (ENTER/ESC)";
            _lblTituloLateral.BackColor = Color.Goldenrod;
            _lblTituloLateral.ForeColor = Color.Black;

            if (_pnlBotoesLateral != null)
            {
                _pnlBotoesLateral.Visible = false;
            }

            if (indexSelecionado >= 0)
            {
                _clbPlaylistsLateral.SelectedIndex = indexSelecionado;
            }

            lblStatus.Text = "Marque as listas para mesclar. ENTER confirma, ESC cancela.";
            lblStatus.ForeColor = Color.Gold;
            _clbPlaylistsLateral.Focus();
        }

        private void CancelarMesclagemPlaylists()
        {
            _modoMesclagemPlaylistsAtivo = false;
            RecarregarPainelLateralAposOperacaoLista();
            lblStatus.Text = "Mesclagem cancelada.";
            lblStatus.ForeColor = Color.LightGray;
        }

        private void ConfirmarMesclagemPlaylists()
        {
            var playlistsSelecionadas = new List<Playlist>();

            for (int i = 0; i < _clbPlaylistsLateral.Items.Count; i++)
            {
                if (!_clbPlaylistsLateral.GetItemChecked(i)) continue;
                if (_clbPlaylistsLateral.Items[i] is Playlist p)
                {
                    playlistsSelecionadas.Add(p);
                }
            }

            if (playlistsSelecionadas.Count == 0)
            {
                MessageBox.Show("Selecione pelo menos uma lista para mesclar.", "Mesclar");
                return;
            }

            string nomeNovaLista = ShowInputBox("Nova Lista", "Nome da nova lista mesclada:");
            nomeNovaLista = (nomeNovaLista ?? "").Trim();
            if (string.IsNullOrWhiteSpace(nomeNovaLista)) return;

            if (_trackRepo.PlaylistNameExists(nomeNovaLista))
            {
                MessageBox.Show("Já existe uma lista com esse nome.", "Mesclar");
                return;
            }

            int novaListaId = _trackRepo.GetOrCreatePlaylist(nomeNovaLista);
            var trackIds = new HashSet<int>();

            foreach (var playlist in playlistsSelecionadas)
            {
                foreach (int trackId in _trackRepo.GetTrackIdsByPlaylist(playlist.Id))
                {
                    trackIds.Add(trackId);
                }
            }

            _trackRepo.ReplaceTracksInPlaylist(novaListaId, trackIds);

            _modoMesclagemPlaylistsAtivo = false;
            _iniService.Write("Player", "LastPlaylistId", novaListaId.ToString());
            LoadPlaylist(novaListaId);
            RecarregarPainelLateralAposOperacaoLista();

            if (_player != null && _allTracks.Count > 0)
            {
                _player.PlayAutomatico(0);
            }

            lblStatus.Text = $"Lista mesclada criada: {nomeNovaLista}";
            lblStatus.ForeColor = Color.LightGreen;
        }

        private async void CopiarPlaylistLateral()
        {
            SuspenderAvisoAEscolher30sParaOperacao("COPIAR");
            try { await CopiarPlaylistLateralCoreAsync(); }
            finally { RetomarAvisoAEscolher30sAposOperacao(); }
        }

        private async Task CopiarPlaylistLateralCoreAsync()
        {
            if (_playlistContextoLateral == null) return;

            var tracks = _trackRepo.GetTracksByPlaylistForManagement(_playlistContextoLateral.Id);
            if (tracks.Count == 0)
            {
                MessageBox.Show("A lista não possui músicas para copiar.", "Copiar Lista");
                return;
            }

            await ExportarMusicasParaPastaAsync(tracks, _playlistContextoLateral.Name, "PLAYLIST_LATERAL");
        }

        private List<Track> ObterMusicasGridVisiveis()
        {
            if (_allTracks == null || _allTracks.Count == 0)
                return new List<Track>();

            int quantidadeVisivel = lvTracks == null || lvTracks.VirtualListSize <= 0
                ? _allTracks.Count
                : Math.Min(lvTracks.VirtualListSize, _allTracks.Count);

            return _allTracks.Take(quantidadeVisivel)
                .Where(track => track != null)
                .GroupBy(track => track.Id)
                .Select(group => group.First())
                .ToList();
        }

        private void CopiarRelacaoMusicasGrid()
        {
            var tracks = ObterMusicasGridVisiveis();
            if (tracks.Count == 0)
                return;

            try
            {
                string relacao = string.Join(Environment.NewLine, tracks.Select(track =>
                    (string.IsNullOrWhiteSpace(track.BandName) ? "Banda desconhecida" : track.BandName.Trim())
                    + " - " + (string.IsNullOrWhiteSpace(track.Title) ? "Sem título" : track.Title.Trim())));
                Clipboard.SetText(relacao);
                LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=RelacaoCopiada OrigemLista={ObterNomeOrigemListaGrid()} Total={tracks.Count}");
                lblStatus.Text = $"Relação copiada: {tracks.Count} músicas.";
                lblStatus.ForeColor = Color.LightGreen;
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=Falha Operacao=COPIAR_RELACAO Motivo={ex.GetType().Name}:{ex.Message}");
                MessageBox.Show(this, "Não foi possível copiar a relação para a área de transferência.", "Copiar relação", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private string ObterNomeOrigemListaGrid()
        {
            if (_listaTemporariaPaisAtiva && !string.IsNullOrWhiteSpace(_nomePaisListaTemporaria))
                return "PAIS_" + _nomePaisListaTemporaria;

            if (_listaAtualEhBanda && !string.IsNullOrWhiteSpace(lblPlaylistTitle?.Text))
                return lblPlaylistTitle.Text.Trim();

            return _currentPlaylistId > 0
                ? (_trackRepo?.GetPlaylistName(_currentPlaylistId) ?? lblPlaylistTitle?.Text ?? "Lista")
                : (lblPlaylistTitle?.Text ?? "Lista");
        }

        private async Task CopiarMusicasGridParaPastaAsync()
        {
            var tracks = ObterMusicasGridVisiveis();
            if (tracks.Count == 0)
                return;

            SuspenderAvisoAEscolher30sParaOperacao("COPIAR_PARA_PASTA");
            try
            {
                await ExportarMusicasParaPastaAsync(tracks, ObterNomeOrigemListaGrid(), "GRID");
            }
            finally
            {
                RetomarAvisoAEscolher30sAposOperacao();
            }
        }

        private async Task ExportarMusicasParaPastaAsync(IList<Track> tracks, string nomePasta, string origem)
        {
            if (tracks == null || tracks.Count == 0)
                return;

            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Escolha a pasta de destino da cópia";

                var driveRemovivel = DriveInfo.GetDrives()
                    .FirstOrDefault(d => d.DriveType == DriveType.Removable && d.IsReady);

                if (driveRemovivel != null)
                {
                    dialog.SelectedPath = driveRemovivel.RootDirectory.FullName;
                }

                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                string pastaDestino = Path.Combine(dialog.SelectedPath, SanitizarNomePasta(nomePasta));
                LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=ExportacaoIniciada OrigemLista={origem} Total={tracks.Count}");
                var resultado = await Task.Run(() => CopiarArquivosParaPasta(tracks, pastaDestino));
                LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=ExportacaoFinalizada Copiados={resultado.Copiados} Ignorados={resultado.Ignorados} Falhas={resultado.Falhas}");
                lblStatus.Text = $"Músicas na lista: {tracks.Count}; arquivos copiados: {resultado.Copiados}; ignorados: {resultado.Ignorados}; falhas: {resultado.Falhas}.";
                lblStatus.ForeColor = resultado.Falhas > 0 ? Color.Gold : Color.LightGreen;
            }
        }

        private ResultadoExportacaoMusicas CopiarArquivosParaPasta(IList<Track> tracks, string pastaDestino)
        {
            var resultado = new ResultadoExportacaoMusicas();
            var caminhosProcessados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Directory.CreateDirectory(pastaDestino);
            }
            catch
            {
                resultado.Falhas = tracks.Count;
                return resultado;
            }

            foreach (var track in tracks)
            {
                string origem = track?.FilePath;
                if (string.IsNullOrWhiteSpace(origem) || !File.Exists(origem))
                {
                    resultado.Ignorados++;
                    continue;
                }

                string caminhoNormalizado;
                try { caminhoNormalizado = Path.GetFullPath(origem); }
                catch { caminhoNormalizado = origem; }
                if (!caminhosProcessados.Add(caminhoNormalizado))
                {
                    resultado.Ignorados++;
                    continue;
                }

                try
                {
                    string destino = MontarDestinoSemConflito(pastaDestino, origem);
                    File.Copy(origem, destino, false);
                    resultado.Copiados++;
                }
                catch
                {
                    resultado.Falhas++;
                }
            }

            return resultado;
        }

        private void AgendarPlaylistDoContextoParaDepois()
        {
            if (_playlistContextoLateral == null) return;

            _proximaListaPendenteId = _playlistContextoLateral.Id;
            lblStatus.Text = "PRÓXIMA LISTA AGENDADA: " + _playlistContextoLateral.Name;
            lblStatus.ForeColor = Color.Gold;
        }

        private void RecarregarPainelLateralAposOperacaoLista()
        {
            _modoMesclagemPlaylistsAtivo = false;
            _playlistContextoLateral = null;
            _clbPlaylistsLateral.ShowCheckboxes = true;
            _clbPlaylistsLateral.HighlightIndex = -1;
            _clbPlaylistsLateral.DisplayMember = "Name";
            _clbPlaylistsLateral.BackColor = Color.FromArgb(45, 45, 48);
            _lblTituloLateral.Text = "Playlists";
            _lblTituloLateral.BackColor = Color.FromArgb(45, 45, 48);
            _lblTituloLateral.ForeColor = Color.White;

            if (_pnlBotoesLateral != null)
            {
                _pnlBotoesLateral.Visible = true;
            }

            if (lvTracks.SelectedIndices.Count > 0)
            {
                int index = lvTracks.SelectedIndices[0];
                if (index >= 0 && index < _allTracks.Count)
                {
                    AtualizarPainelLateral(_allTracks[index]);
                    return;
                }
            }

            if (_painelLateralMostrandoBandas)
            {
                LoadBandasLateral();
            }
            else
            {
                LoadPlaylistsLateral();
            }
        }

        private void CancelarSelecaoAgendada()
        {
            _modoEscolhendoProximaLista = false;

            if (_painelLateralMostrandoBandas)
            {
                MostrarBandasNoPainelLateral();
            }
            else
            {
                // 1. Resetar o Label de TÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â­tulo (ForÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ando a cor original do painel lateral)
                _lblTituloLateral.Text = "Playlists";
                _lblTituloLateral.BackColor = Color.FromArgb(45, 45, 48); // Cor exata do _pnlLateral
                _lblTituloLateral.ForeColor = Color.White;

                // 2. Resetar a Lista Lateral
                _clbPlaylistsLateral.BackColor = Color.FromArgb(45, 45, 48);

                // 3. Recarrega as listas sem filtro (Modo normal)
                LoadPlaylistsLateral(filtrarAtual: false);

                // 4. Se houver mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica selecionada, restaura os checks dela
                if (lvTracks.SelectedIndices.Count > 0)
                {
                    AtualizarPainelLateral(_allTracks[lvTracks.SelectedIndices[0]]);
                }
            }

            // 5. O SEGREDO: ForÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ar o Windows a redesenhar o painel agora mesmo
            _pnlLateral.Refresh();
            _lblTituloLateral.Refresh();

            LogService.GravarInfo("Interface", "Visual restaurado após cancelamento.");
        }

        private void CancelarTrocaBanda()
        {
            _modoTrocaBandaAtivo = false;
            _trackEmTrocaDeBanda = null;
            _bandasEmSelecao.Clear();

            _clbPlaylistsLateral.ShowCheckboxes = true;
            _clbPlaylistsLateral.HighlightIndex = -1;
            _clbPlaylistsLateral.DisplayMember = "Name";
            _clbPlaylistsLateral.BackColor = Color.FromArgb(45, 45, 48);

            _lblTituloLateral.Text = "Playlists";
            _lblTituloLateral.BackColor = Color.FromArgb(45, 45, 48);
            _lblTituloLateral.ForeColor = Color.White;

            if (_pnlBotoesLateral != null)
            {
                _pnlBotoesLateral.Visible = !_painelLateralMostrandoBandas;
            }

            if (lvTracks.SelectedIndices.Count > 0)
            {
                int index = lvTracks.SelectedIndices[0];
                if (index >= 0 && index < _allTracks.Count)
                {
                    AtualizarPainelLateral(_allTracks[index]);
                }
            }
            else if (_painelLateralMostrandoBandas)
            {
                LoadBandasLateral();
            }
            else
            {
                _clbPlaylistsLateral.Items.Clear();
            }

            if (_player.CurrentTrack != null)
            {
                lblStatus.Text = $"Tocando: {_player.CurrentTrack.Title} - {_player.CurrentTrack.BandName}";
                lblStatus.ForeColor = Color.LightGreen;
            }

            _clbPlaylistsLateral.Refresh();
        }

        private void AdicionarBandaNaTroca()
        {
            if (_trackEmTrocaDeBanda == null) return;

            string nomeBanda = ShowInputBox("Nova Banda", "Digite o nome da banda:");
            nomeBanda = (nomeBanda ?? "").Trim();

            if (string.IsNullOrWhiteSpace(nomeBanda))
            {
                return;
            }

            int novaBandaId = _trackRepo.GetOrInsertBand(nomeBanda);
            var novaBanda = new Band { Id = novaBandaId, Name = nomeBanda };
            ConfirmarTrocaBanda(novaBanda);
        }

        private void ConfirmarTrocaBanda(Band novaBanda)
        {
            if (_trackEmTrocaDeBanda == null || novaBanda == null) return;

            var track = _trackEmTrocaDeBanda;
            int bandaAntigaId = track.BandId;

            _trackRepo.UpdateTrackBand(track.Id, novaBanda.Id);

            track.BandId = novaBanda.Id;
            track.BandName = novaBanda.Name;

            if (bandaAntigaId > 0 && bandaAntigaId != novaBanda.Id)
            {
                _trackRepo.DeleteBandIfUnused(bandaAntigaId);
            }

            bool musicaAtual = (_player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id);
            if (musicaAtual)
            {
                _player.CurrentTrack.BandId = novaBanda.Id;
                _player.CurrentTrack.BandName = novaBanda.Name;
            }

            lvTracks.Refresh();
            CancelarTrocaBanda();

            if (musicaAtual)
            {
                lblStatus.Text = $"Tocando: {track.Title} - {track.BandName}";
            }
            else
            {
                lblStatus.Text = $"Banda alterada: {track.Title} -> {novaBanda.Name}";
            }
            lblStatus.ForeColor = Color.LightGreen;
        }

        private void _clbPlaylistsLateral_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;

            int index = _clbPlaylistsLateral.IndexFromPoint(e.Location);

            if (index != ListBox.NoMatches)
            {
                if (_modoTrocaBandaAtivo)
                {
                    _clbPlaylistsLateral.SelectedIndex = index;

                    if (index == 0)
                    {
                        AdicionarBandaNaTroca();
                    }

                    return;
                }

                if (_painelLateralMostrandoBandas)
                {
                    _clbPlaylistsLateral.SelectedIndex = index;
                    return;
                }

                if (_modoMesclagemPlaylistsAtivo)
                {
                    bool estadoAtualC = _clbPlaylistsLateral.GetItemChecked(index);
                    _clbPlaylistsLateral.SetItemChecked(index, !estadoAtualC);
                    _clbPlaylistsLateral.SelectedIndex = index;
                    return;
                }

                // Alterna o estado usando o novo componente
                bool estadoAtual = _clbPlaylistsLateral.GetItemChecked(index);
                _clbPlaylistsLateral.SetItemChecked(index, !estadoAtual);

                // MantÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©m a seleÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o visual
                _clbPlaylistsLateral.SelectedIndex = index;

                // Ativa o botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o de cÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³pia
                HabilitarBotaoCopiar();
            }
        }

        private void _clbPlaylistsLateral_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;

            CheckedListBox lista = (CheckedListBox)sender;
            bool isChecked = lista.GetItemChecked(e.Index);
            bool isSelected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
            string texto = lista.Items[e.Index].ToString();

            // 1. FUNDO DA LINHA
            Color corFundo = isSelected ? Color.FromArgb(60, 60, 60) : lista.BackColor;
            using (Brush bFundo = new SolidBrush(corFundo))
            {
                e.Graphics.FillRectangle(bFundo, e.Bounds);
            }

            // 2. DIMENSÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¢ES DO CHECKBOX GIGANTE
            int tamanhoBox = 38; // Aqui vocÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âª define o tamanho real do quadrado
            int margemEsq = 10;
            int yBox = e.Bounds.Y + (e.Bounds.Height - tamanhoBox) / 2;
            Rectangle rectBox = new Rectangle(margemEsq, yBox, tamanhoBox, tamanhoBox);

            // 3. DESENHAR O QUADRADO (Borda)
            using (Pen pBorda = new Pen(Color.Gray, 2))
            {
                e.Graphics.DrawRectangle(pBorda, rectBox);
            }

            // 4. DESENHAR O "CHECK" (Preenchimento quando marcado)
            if (isChecked)
            {
                // Desenha um quadrado interno sÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³lido para ser bem visÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â­vel
                using (Brush bCheck = new SolidBrush(Color.LightGreen))
                {
                    // Margem interna de 5px para o preenchimento nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o encostar na borda
                    e.Graphics.FillRectangle(bCheck, rectBox.X + 5, rectBox.Y + 5, tamanhoBox - 9, tamanhoBox - 9);
                }
            }

            // 5. DESENHAR O TEXTO
            // Mantemos a fonte que vocÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âª jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ definiu como constante, sem alterÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡-la
            Color corTexto = isSelected ? Color.White : Color.LightGray;
            using (Brush bTexto = new SolidBrush(corTexto))
            {
                float xTexto = rectBox.Right + 15; // EspaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§o apÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³s o check gigante
                float yTexto = e.Bounds.Y + (e.Bounds.Height - e.Font.Height) / 2.0f;

                e.Graphics.DrawString(texto, e.Font, bTexto, xTexto, yTexto);
            }
        }

        private void HabilitarBotaoCopiar()
        {
            // SÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³ habilita se nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o estiver carregando a lista programaticamente
            if (!this.CarregandoListas)
            {
                if (!_btnCopiarLat.Enabled)
                {
                    _btnCopiarLat.Enabled = true;
                    _btnCopiarLat.BackColor = Color.LightGreen;
                }
            }
        }

        private void _clbPlaylistsLateral_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (this.CarregandoListas == false)
            {
                this.BeginInvoke(new Action(() =>
                {
                    // Se o usuÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡rio mexeu em qualquer check, habilitamos o Copiar
                    _btnCopiarLat.Enabled = true;
                    _btnCopiarLat.BackColor = Color.LightGreen;
                }));
            }
        }

        private void BtnExcluirLat_Click(object sender, EventArgs e)
        {
            SuspenderAvisoAEscolher30sParaOperacao("APAGAR");
            try { BtnExcluirLatCore(sender, e); }
            finally { RetomarAvisoAEscolher30sAposOperacao(); }
        }

        private void BtnExcluirLatCore(object sender, EventArgs e)
        {
            // 1. ValidaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o de SeguranÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§a
            if (_trackEmEdicao == null)
            {
                MessageBox.Show("Nenhuma música selecionada para exclusão.", "Aviso");
                return;
            }

            // 2. Mensagem de ConfirmaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o
            var resposta = MessageBox.Show(
                $"Tem certeza que deseja excluir definitivamente a música?\n\n" +
                $"Título: {_trackEmEdicao.Title}\n" +
                $"Banda: {_trackEmEdicao.BandName}",
                "Confirmar Exclusão",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (resposta != DialogResult.Yes) return;

            // --- NOVA LÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã…â€œGICA DE PLAYBACK ---
            int trackIdRemovida = _trackEmEdicao.Id;
            int indiceParaTocarDepois = _allTracks.FindIndex(t => t != null && t.Id == trackIdRemovida);
            int trackAtualId = _player?.CurrentPlaybackTrackId ?? _player?.CurrentTrack?.Id ?? 0;
            bool estavaTocandoEsta = trackAtualId == trackIdRemovida;
            bool listaAtualAEscolher = ListaAtualEhAEscolher();
            Debug.WriteLine($"[REMOVE FLOW] Inicio trackId={trackIdRemovida} indexAtual={indiceParaTocarDepois} countAntes={_allTracks?.Count ?? 0} atual={estavaTocandoEsta} listaAEscolher={listaAtualAEscolher}");

            if (estavaTocandoEsta)
            {
                _player.PararPorRemocaoManual("BtnExcluirLat_Click");
                if (listaAtualAEscolher)
                {
                    _fimNaturalNaListaAEscolher = false;
                    if (_trackFinalizadaNaturalmenteId == trackIdRemovida)
                        _trackFinalizadaNaturalmenteId = null;
                    Debug.WriteLine($"[AESCOLHER] Remocao manual nao conta aprovada trackId={trackIdRemovida}");
                }
            }
            // -------------------------------

            try
            {
                // 3. Tenta apagar o arquivo fÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â­sico
                if (System.IO.File.Exists(_trackEmEdicao.FilePath))
                {
                    File.Delete(_trackEmEdicao.FilePath);
                }
            }
            catch (Exception ex)
            {
                var respErro = MessageBox.Show(
                    $"Não foi possível apagar o arquivo físico.\nErro: {ex.Message}\n\nDeseja remover a música do banco de dados mesmo assim?",
                    "Erro ao Apagar Arquivo",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Error);

                if (respErro != DialogResult.Yes) return;

                _trackRepo.AdicionarParaApagarDepois(_trackEmEdicao.FilePath, _trackEmEdicao.BandName);
            }

            // 4. Remove do Banco de Dados
            _trackRepo.RemoverMusicaDefinitivamente(_trackEmEdicao.Id);
            if (listaAtualAEscolher)
                RegistrarDecisaoAvaliacaoAEscolher(trackIdRemovida, false, "APAGAR");

            // 5. Atualiza memÃƒÂ³ria, player e interface na mesma ordem.
            var trackParaRemover = _allTracks.FirstOrDefault(t => t != null && t.Id == trackIdRemovida);
            if (trackParaRemover != null)
                _allTracks.Remove(trackParaRemover);

            int countDepois = _allTracks?.Count ?? 0;
            Debug.WriteLine($"[REMOVE FLOW] Removido do banco/lista trackId={trackIdRemovida}");
            Debug.WriteLine($"[REMOVE FLOW] countDepois={countDepois}");

            if (_player != null)
            {
                _player.AplicarRegraPularPulado = !_listaAtualEhBanda;
                _player.SetPlaylist(_allTracks);

                if (!estavaTocandoEsta && trackAtualId > 0 && countDepois > 0)
                {
                    int indiceAtual = _allTracks.FindIndex(t => t != null && t.Id == trackAtualId);
                    if (indiceAtual >= 0)
                        _player.AtualizarIndiceAposRemocao(indiceAtual);
                }

                Debug.WriteLine($"[REMOVE FLOW] Playlist interna sincronizada count={countDepois}");
            }

            if (lvTracks != null)
            {
                SincronizarVirtualListSize("RemocaoMusicaAtual");
                lvTracks.Invalidate();
            }

            AtualizarContadorDeMusicas();
            if (_clbPlaylistsLateral != null)
                _clbPlaylistsLateral.Items.Clear();
            lblStatus.Text = "Música excluída com sucesso.";
            _trackEmEdicao = null;

            if (countDepois == 0)
            {
                Debug.WriteLine("[REMOVE FLOW] Lista ficou vazia apos remocao");
                LimparSelecaoGridSegura();
                AtualizarTextoBotaoPlay();
                AtualizarStatusCue();
                TratarAEscolherSemFaixasAposRemocao(listaAtualAEscolher, estavaTocandoEsta);
                Debug.WriteLine("[REMOVE FLOW] Fim sem avancar");
                return;
            }

            if (estavaTocandoEsta)
            {
                if (indiceParaTocarDepois < 0)
                    indiceParaTocarDepois = 0;
                if (indiceParaTocarDepois >= countDepois)
                    indiceParaTocarDepois = countDepois - 1;

                Debug.WriteLine($"[REMOVE FLOW] Tocando proxima apos remocao index={indiceParaTocarDepois} count={countDepois}");
                _player.PlayAutomatico(indiceParaTocarDepois);
            }
            else
            {
                Debug.WriteLine("[REMOVE FLOW] Fim sem avancar");
            }
        }

        private void TratarAEscolherSemFaixasAposRemocao(bool listaAtualAEscolher, bool estavaTocandoEsta)
        {
            if (!listaAtualAEscolher || !estavaTocandoEsta || _player == null || !_player.ProgramacaoAtiva)
                return;

            Debug.WriteLine("[REMOVE FLOW] AESCOLHER sem continuidade; recalculando Programacao pelo horario atual");
            _player.ForcarVerificacaoProgramacao();
        }

        private void SalvarEdicaoLateral(string modo)
        {
            SuspenderAvisoAEscolher30sParaOperacao(modo == "MOVER" ? "MOVER" : "COPIAR");
            try
            {
                if (_trackEmEdicao != null)
                    SalvarEdicaoLateralCore(modo);
            }
            finally { RetomarAvisoAEscolher30sAposOperacao(); }
        }

        private void SalvarEdicaoLateralCore(string modo)
        {
            if (_trackEmEdicao == null) return;
            int trackIdEditado = _trackEmEdicao.Id;

            int? novaListaId = null;

            // 1. Tratamento de Nova Lista
            if (_clbPlaylistsLateral.GetItemChecked(0))
            {
                string nome = ShowInputBox("Digite o nome da nova Playlist:", "Nova Lista");
                if (string.IsNullOrWhiteSpace(nome)) return;
                novaListaId = _trackRepo.GetOrCreatePlaylist(nome);
            }

            // --- NOVA LÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã…â€œGICA DE PLAYBACK (Apenas para MOVER) ---
            bool precisaPular = false;
            int indiceParaTocarDepois = -1;
            bool listaAtualAEscolher = ListaAtualEhAEscolher();

            // Se for MOVER e estiver tocando a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica atual, preparamos o pulo
            int trackAtualId = _player?.CurrentPlaybackTrackId ?? _player?.CurrentTrack?.Id ?? 0;
            if (modo == "MOVER" && trackAtualId > 0 && trackAtualId == _trackEmEdicao.Id)
            {
                precisaPular = true;
                indiceParaTocarDepois = _allTracks.IndexOf(_trackEmEdicao);

                // NÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o precisamos dar Stop forÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ado aqui pois nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o vamos deletar o arquivo,
                // mas o Play() logo abaixo cuidarÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ da transiÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o.
            }
            // ----------------------------------------------------

            // 2. LÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³gica MOVER: Limpa playlists anteriores
            if (modo == "MOVER")
            {
                _trackRepo.LimparMusicaDeTodasPlaylists(_trackEmEdicao.Id);
            }

            // 3. AssociaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes
            for (int i = 0; i < _clbPlaylistsLateral.Items.Count; i++)
            {
                if (i == 0) // Nova Lista
                {
                    if (novaListaId.HasValue)
                        _trackRepo.AddTrackToPlaylist(novaListaId.Value, _trackEmEdicao.Id);
                    continue;
                }

                if (_clbPlaylistsLateral.GetItemChecked(i))
                {
                    if (_clbPlaylistsLateral.Items[i] is Playlist p)
                    {
                        if (modo == "MOVER" && p.Id == _currentPlaylistId) continue;
                        _trackRepo.AddTrackToPlaylist(p.Id, _trackEmEdicao.Id);
                    }
                }
            }

            // 4. FinalizaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o
            if (modo == "MOVER")
            {
                _allTracks.Remove(_trackEmEdicao);
                if (!precisaPular)
                    _player.SetPlaylist(_allTracks);
                SincronizarVirtualListSize("AtualizacaoGrid");
                lvTracks.Refresh();
                AtualizarContadorDeMusicas();

                _clbPlaylistsLateral.Items.Clear();

                if (_allTracks.Count == 0)
                {
                    if (precisaPular)
                    {
                        _player.PararPorRemocaoManual("SalvarEdicaoLateral:MOVER");
                        _player.AplicarRegraPularPulado = !_listaAtualEhBanda;
                    }
                    _player.SetPlaylist(_allTracks);
                    if (precisaPular)
                        TratarAEscolherSemFaixasAposRemocao(listaAtualAEscolher, true);
                }
                else if (precisaPular)
                {
                    _player.AplicarRegraPularPulado = !_listaAtualEhBanda;
                    _player.SetPlaylist(_allTracks);
                    if (indiceParaTocarDepois >= _allTracks.Count) indiceParaTocarDepois = 0;
                    _player.PlayAutomatico(indiceParaTocarDepois);
                }

                _trackEmEdicao = null;
            }
            else // MODO COPIAR
            {
                lblStatus.Text = $"Cópia de '{_trackEmEdicao.Title}' realizada com sucesso.";
                lblStatus.ForeColor = Color.Cyan;
                AtualizarPainelLateral(_trackEmEdicao);
                _btnCopiarLat.BackColor = Color.Gray;
                _btnCopiarLat.Enabled = false;
            }

            if (listaAtualAEscolher && (modo == "COPIAR" || modo == "MOVER"))
                RegistrarAprovacaoSePersistida(trackIdEditado, modo);
        }

        private void ProcessarFimNaturalDaFaixa(Track track)
        {
            if (track == null || IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                if (!IsHandleCreated)
                {
                    Debug.WriteLine($"[AE-FIM-NATURAL] Evento=Falha Etapa=UI Motivo=HandleIndisponivel TrackId={track.Id}");
                    return;
                }

                try
                {
                    Invoke(new Action(() => ProcessarFimNaturalDaFaixa(track)));
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[AE-FIM-NATURAL] Evento=Falha Etapa=InvokeUI TrackId={track.Id} Motivo={ex.Message}");
                }
                return;
            }

            try
            {
                if (_listaTemporariaPaisAtiva)
                {
                    int indice = _allTracks.FindIndex(item => item != null && item.Id == track.Id);
                    int proximoIndice = indice + 1;
                    if (proximoIndice >= 0 && proximoIndice < _allTracks.Count)
                    {
                        Track proxima = _allTracks[proximoIndice];
                        LogService.GravarEventoDiagnostico($"[PAIS-LISTA] Evento=ProximaMusica TrackId={proxima.Id}");
                    }
                    else
                    {
                        AtualizarTextoBotaoPlay();
                        lblStatus.Text = "Lista do país concluída.";
                        lblStatus.ForeColor = Color.LightGreen;
                        LogService.GravarEventoDiagnostico("[PAIS-LISTA] Evento=ListaTemporariaEncerrada Motivo=FIM");
                    }
                    return;
                }

                CancelarAvisoAEscolher30s("FIM_NATURAL");
                OcultarAvisoScanner();
                AtualizarTextoBotaoPlay();
                _trackFinalizadaNaturalmenteId = track.Id;
                int playlistId = _currentPlaylistId;
                _fimNaturalNaListaAEscolher = EhPlaylistAEscolher(_trackRepo.GetPlaylistName(playlistId));

                if (_fimNaturalNaListaAEscolher)
                {
                    RegistrarDecisaoAvaliacaoAEscolher(track.Id, null, "FIM_NATURAL");
                    Debug.WriteLine($"[AE-FIM-NATURAL] Evento=FimDetectado TrackId={track.Id} PlaylistId={playlistId} FimNatural=True");
                    int quantidadeAntes = _allTracks?.Count ?? 0;
                    ValidarPermanenciaNaListaAEscolher(track, true);
                    bool removida = (_allTracks?.Count ?? 0) < quantidadeAntes;
                    Debug.WriteLine($"[AE-FIM-NATURAL] Evento=Conclusao TrackId={track.Id} RemovidoAEscolher={removida} Motivo={(removida ? "OutraPlaylistNormal" : "SemOutraPlaylistNormalOuVinculoJaAusente")}");
                    if (removida)
                    {
                        bool indiceSincronizado = _player.SincronizarRemocaoNaturalAEscolher(track.Id, _allTracks);
                        SincronizarVirtualListSize("FimNaturalAEscolher");
                        if (lvTracks != null && !lvTracks.IsDisposed)
                            lvTracks.Refresh();

                        int proximoIndice = _player.CurrentIndex + 1;
                        Track proxima = _allTracks != null && proximoIndice >= 0 && proximoIndice < _allTracks.Count
                            ? _allTracks[proximoIndice]
                            : null;
                        Debug.WriteLine($"[AE-FIM-NATURAL] Evento=ProximaFaixa TrackAnteriorId={track.Id} ProximoTrackId={proxima?.Id.ToString() ?? "null"} ProximoIndice={(proxima == null ? -1 : proximoIndice)} IndiceSincronizado={indiceSincronizado}");
                    }
                }

                if (_retornoAEscolherAposScanPendente && _trackIdRetornoAEscolherAposScan == track.Id)
                {
                    int idAEscolher = _trackRepo.GetOrCreatePlaylist("AEscolher");
                    _retornoAEscolherAposScanPendente = false;
                    _trackIdRetornoAEscolherAposScan = null;
                    _player.SolicitarTrocaDePlaylistAposFimNatural(idAEscolher);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AE-FIM-NATURAL] Evento=Falha Etapa=Processamento TrackId={track.Id} Motivo={ex.Message}");
            }
        }

        private void ValidarPermanenciaNaListaAEscolher(Track track, bool fimNatural)
        {
            if (!fimNatural)
            {
                Debug.WriteLine($"[AESCOLHER] Nao incrementou motivo=FimNaoNatural trackId={track?.Id.ToString() ?? "null"}");
                return;
            }

            ValidarPermanenciaNaListaAEscolher(track);
        }
        private void ValidarPermanenciaNaListaAEscolher(Track track)
        {
            if (track == null) return;

            // 1. SÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³ executa se estivermos visualizando a lista "AESCOLHER"
            // (Ajuste o texto abaixo se o nome da sua lista for ligeiramente diferente)
            if (!lblPlaylistTitle.Text.Trim().Equals("AESCOLHER", StringComparison.OrdinalIgnoreCase))
                return;

            // 2. Consulta em quantas playlists essa mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡
            var listasNormaisDaMusica = _trackRepo.GetPlaylistsNormaisByMusicaId(track.Id, _currentPlaylistId);
            Debug.WriteLine($"[AE-FIM-NATURAL] Evento=VerificarAssociacao TrackId={track.Id} ExisteOutraPlaylist={listasNormaisDaMusica.Count > 0} QuantidadeOutrasPlaylists={listasNormaisDaMusica.Count}");

            // 3. SE a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica estiver em mais de uma lista (AEscolher + Outra), ela sai da triagem
            if (listasNormaisDaMusica.Count > 0
                && _trackRepo.RemoverVinculoMusicaDaListaSeExistir(track.Id, _currentPlaylistId))
            {
                Debug.WriteLine($"[AE-FIM-NATURAL] Evento=Remocao TrackId={track.Id} AEscolherId={_currentPlaylistId} Removido=True");
                // Remove do Banco de Dados (apenas da relaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o com AEscolher)
                IncrementarContadorAprovadasDoDia();

                // Remove da MemÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³ria e da Grid Visual
                // Usamos LINQ para garantir que estamos tirando o objeto certo
                var trackNaMemoria = _allTracks.FirstOrDefault(t => t.Id == track.Id);
                if (trackNaMemoria != null)
                {
                    _allTracks.Remove(trackNaMemoria);
                }

                SincronizarVirtualListSize("AtualizacaoGrid");
                lvTracks.Refresh();
                AtualizarContadorDeMusicas();

                // Se a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica que sumiu era a que estava no painel lateral, limpamos o painel
                if (_trackEmEdicao != null && _trackEmEdicao.Id == track.Id)
                {
                    _clbPlaylistsLateral.Items.Clear();
                }
            }
            else
            {
                Debug.WriteLine($"[AE-FIM-NATURAL] Evento={(listasNormaisDaMusica.Count > 0 ? "Remocao" : "Permanecer")} TrackId={track.Id} AEscolherId={_currentPlaylistId} Removido=False Motivo={(listasNormaisDaMusica.Count > 0 ? "VinculoAEscolherJaAusente" : "SemOutraPlaylistNormal")}");
            }
        }

        private void CarregarContadorAprovadasDoDia()
        {
            var hoje = DateTime.Today;
            string dataSalva = _iniService.Read("AEscolher", "AprovadasData", string.Empty);
            string contadorSalvo = _iniService.Read("AEscolher", "AprovadasContador", "0");

            if (!DateTime.TryParse(dataSalva, out var dataReferencia) || dataReferencia.Date != hoje)
            {
                _contadorAprovadasDiaReferencia = hoje;
                _contadorAprovadasDia = 0;
                SalvarContadorAprovadasDoDia();
            }
            else
            {
                _contadorAprovadasDiaReferencia = dataReferencia.Date;
                int.TryParse(contadorSalvo, out _contadorAprovadasDia);
            }

            AtualizarStatusCue();
        }

        private void IncrementarContadorAprovadasDoDia()
        {
            if (_contadorAprovadasDiaReferencia.Date != DateTime.Today)
            {
                _contadorAprovadasDiaReferencia = DateTime.Today;
                _contadorAprovadasDia = 0;
            }

            _contadorAprovadasDia++;
            SalvarContadorAprovadasDoDia();
            AtualizarStatusCue();
        }

        private void SalvarContadorAprovadasDoDia()
        {
            try
            {
                _iniService.Write("AEscolher", "AprovadasData", _contadorAprovadasDiaReferencia.ToString("yyyy-MM-dd"));
                _iniService.Write("AEscolher", "AprovadasContador", _contadorAprovadasDia.ToString());
            }
            catch (Exception ex)
            {
                LogService.GravarErro("SalvarContadorAprovadasDoDia", ex);
            }
        }

        private string CaminhoCicloAvaliacaoAEscolher => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "XP3", "AEscolher_Avaliacao_v1.txt");

        private void CarregarCicloAvaliacaoAEscolher()
        {
            try
            {
                var playlist = _trackRepo.GetAllPlaylists()
                    .FirstOrDefault(item => item != null && EhPlaylistAEscolher(item.Name));
                _playlistIdAEscolherCiclo = playlist?.Id ?? -1;

                string caminho = CaminhoCicloAvaliacaoAEscolher;
                if (File.Exists(caminho))
                {
                    string[] linhas = File.ReadAllLines(caminho, Encoding.UTF8);
                    if (linhas.Length == 0 || linhas[0].Trim() != "XP3_AESCOLHER_AVALIACAO_V1")
                        throw new InvalidDataException("Versao ou cabecalho do ciclo desconhecido.");

                    foreach (string linha in linhas.Skip(1))
                    {
                        int separador = linha.IndexOf('=');
                        if (separador <= 0) continue;
                        string chave = linha.Substring(0, separador).Trim();
                        string valor = linha.Substring(separador + 1).Trim();
                        if (chave == "Total") AdicionarIds(_musicasNoCicloAvaliacaoAEscolher, valor);
                        else if (chave == "Avaliadas") AdicionarIds(_musicasAvaliadasNoCicloAEscolher, valor);
                        else if (chave == "Aprovadas") AdicionarIds(_musicasAprovadasNoCicloAEscolher, valor);
                        else if (chave == "Escutadas") AdicionarIdentidadesEscutadas(valor);
                        else if (chave == "SuspensaAposImportacao") _recomendacaoAEscolherSuspensaAposImportacao = valor == "1";
                    }

                    _musicasNoCicloAvaliacaoAEscolher.UnionWith(_musicasAvaliadasNoCicloAEscolher);
                    _musicasNoCicloAvaliacaoAEscolher.UnionWith(_musicasAprovadasNoCicloAEscolher);
                    _musicasAvaliadasNoCicloAEscolher.UnionWith(_musicasAprovadasNoCicloAEscolher);
                }

                RegistrarLogPrevisao("Inicializacao", "Total=" + _musicasNoCicloAvaliacaoAEscolher.Count
                    + " Avaliadas=" + _musicasAvaliadasNoCicloAEscolher.Count
                    + " Aprovadas=" + _musicasAprovadasNoCicloAEscolher.Count
                    + " Restantes=" + Math.Max(0, _musicasNoCicloAvaliacaoAEscolher.Count - _musicasAvaliadasNoCicloAEscolher.Count));
                RegistrarLogPrevisao("AuditoriaCiclo", "Total=" + _musicasNoCicloAvaliacaoAEscolher.Count
                    + " Avaliadas=" + _musicasAvaliadasNoCicloAEscolher.Count
                    + " Aprovadas=" + _musicasAprovadasNoCicloAEscolher.Count
                    + " Restantes=" + Math.Max(0, _musicasNoCicloAvaliacaoAEscolher.Count - _musicasAvaliadasNoCicloAEscolher.Count)
                    + " Escutadas=" + _musicasEscutadasNoCicloAEscolher.Count
                    + " Ciclo=ACUMULADO_SEM_DELIMITADOR OrigemDados=ArquivoLocal_E89 TrackIdReutilizacao=NAO_VERIFICADA_NO_BANCO_EFETIVO");
                AtualizarIndicadoresAvaliacaoAEscolher(true);
            }
            catch (Exception ex)
            {
                _cicloAvaliacaoPersistenciaDisponivel = false;
                RegistrarLogPrevisao("Falha", "Etapa=Carregamento Motivo=" + ex.GetType().Name);
            }
        }

        private static void AdicionarIds(HashSet<int> destino, string lista)
        {
            if (destino == null || string.IsNullOrWhiteSpace(lista)) return;
            foreach (string parte in lista.Split(','))
                if (int.TryParse(parte, out int id) && id > 0)
                    destino.Add(id);
        }

        private void AdicionarIdentidadesEscutadas(string lista)
        {
            if (string.IsNullOrWhiteSpace(lista)) return;
            foreach (string identidade in lista.Split(','))
            {
                string valor = identidade.Trim();
                if (valor.Length == 64 && valor.All(Uri.IsHexDigit))
                    _musicasEscutadasNoCicloAEscolher.Add(valor);
            }
        }

        private void SalvarCicloAvaliacaoAEscolher()
        {
            if (!_cicloAvaliacaoPersistenciaDisponivel) return;
            string caminho = CaminhoCicloAvaliacaoAEscolher;
            string temporario = caminho + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(caminho));
                string[] linhas =
                {
                    "XP3_AESCOLHER_AVALIACAO_V1",
                    "Total=" + string.Join(",", _musicasNoCicloAvaliacaoAEscolher.OrderBy(id => id)),
                    "Avaliadas=" + string.Join(",", _musicasAvaliadasNoCicloAEscolher.OrderBy(id => id)),
                    "Aprovadas=" + string.Join(",", _musicasAprovadasNoCicloAEscolher.OrderBy(id => id)),
                    "Escutadas=" + string.Join(",", _musicasEscutadasNoCicloAEscolher.OrderBy(chave => chave, StringComparer.OrdinalIgnoreCase)),
                    "SuspensaAposImportacao=" + (_recomendacaoAEscolherSuspensaAposImportacao ? "1" : "0")
                };
                File.WriteAllLines(temporario, linhas, new UTF8Encoding(false));
                if (File.Exists(caminho)) File.Replace(temporario, caminho, null);
                else File.Move(temporario, caminho);
                LogService.GravarEventoDiagnostico("[AE-ESCUTADAS] Evento=Persistencia Resultado=SUCESSO Total=" + _musicasEscutadasNoCicloAEscolher.Count);
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico("[AE-ESCUTADAS] Evento=Persistencia Resultado=FALHA Motivo=" + ex.GetType().Name);
                RegistrarLogPrevisao("Falha", "Etapa=Persistencia Motivo=" + ex.GetType().Name);
                try
                {
                    if (File.Exists(temporario)) File.Delete(temporario);
                }
                catch (Exception limpezaEx)
                {
                    Debug.WriteLine("[AE-PREVISAO] Falha ao limpar temporario: " + limpezaEx.GetType().Name);
                }
            }
        }

        private void RegistrarLogPrevisao(string evento, string detalhes)
        {
            LogService.GravarEventoDiagnostico("[AE-PREVISAO] Evento=" + evento + " " + detalhes);
        }

        private void CarregarRodadasAvaliacaoAEscolher()
        {
            try
            {
                _roundStateAEscolher = _roundStoreAEscolher.LoadState();
                var ativa = _roundStoreAEscolher.GetActiveRound(_roundStateAEscolher);
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EstadoCarregado RodadaAtiva="
                    + (ativa?.RoundId ?? "NENHUMA") + " Resultado=SUCESSO V2=" + _roundStoreAEscolher.FilePath);
                AtualizarMensagemPrevisaoAEscolher("CARREGAMENTO_V2");
            }
            catch (Exception ex)
            {
                _roundStoreAEscolherDisponivel = false;
                _roundStoreAEscolherCorrompido = true;
                _roundStateAEscolher = null;
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EstadoCarregado RodadaAtiva=INDETERMINADA Resultado=FALHA Motivo=" + ex.GetType().Name);
                lblStatus.Text = "O estado das rodadas AEscolher não pôde ser carregado. Dados preservados; estatísticas v2 desativadas nesta sessão.";
                lblStatus.ForeColor = Color.Orange;
            }
        }

        private void BtnNovaSelecaoAEscolher_Click(object sender, EventArgs e)
        {
            if (_criandoRodadaAEscolher || !ListaAtualEhAEscolher() || _roundStoreAEscolherCorrompido || !_roundStoreAEscolherDisponivel)
                return;

            LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=NovaSelecaoSolicitada RodadaAtual=" + (ObterRodadaAtivaAEscolher()?.RoundId ?? "NENHUMA"));
            var resposta = MessageBox.Show(
                "Iniciar uma nova seleção?\r\n\r\nAs estatísticas anteriores serão preservadas.\r\nA nova seleção começará com contadores independentes.\r\nNenhuma música ou playlist será apagada.",
                "XP3 — Nova seleção", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (resposta != DialogResult.Yes)
            {
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=NovaSelecaoCancelada");
                return;
            }

            _criandoRodadaAEscolher = true;
            AtualizarIndicadoresAvaliacaoAEscolher(false);
            try
            {
                int playlistId = ObterPlaylistAEscolherIdPersistida();
                var tracksPendentes = _trackRepo.GetTracksByPlaylist(playlistId)
                    .Where(track => track != null && _trackRepo.GetPlaylistsNormaisByMusicaId(track.Id, playlistId).Count == 0)
                    .ToList();

                var anterior = ObterRodadaAtivaAEscolher();
                var candidato = _roundStoreAEscolher.CreateRoundAndSave(_roundStateAEscolher, tracksPendentes);
                _roundStateAEscolher = candidato;
                var nova = ObterRodadaAtivaAEscolher();
                if (anterior != null)
                    LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=RodadaAnteriorEncerrada RodadaId=" + anterior.RoundId);
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=RodadaCriada RodadaId=" + nova.RoundId + " Participantes=" + nova.Participants.Count);
                lblStatus.Text = "Nova seleção iniciada. Participantes: " + nova.Participants.Count;
                lblStatus.ForeColor = Color.LightGreen;
                AtualizarMensagemPrevisaoAEscolher("NOVA_SELECAO");
                AtualizarIndicadoresAvaliacaoAEscolher(true);
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Falha Etapa=CriarNovaSelecao Motivo=" + ex.GetType().Name);
                lblStatus.Text = "Não foi possível salvar a nova seleção. A seleção anterior foi preservada.";
                lblStatus.ForeColor = Color.Orange;
                AtualizarIndicadoresAvaliacaoAEscolher(true);
            }
            finally
            {
                _criandoRodadaAEscolher = false;
                AtualizarIndicadoresAvaliacaoAEscolher(false);
            }
        }

        private AEscolherRound ObterRodadaAtivaAEscolher()
        {
            return _roundStoreAEscolherDisponivel
                ? _roundStoreAEscolher.GetActiveRound(_roundStateAEscolher)
                : null;
        }

        private Track ObterTrackParaRodada(int trackId)
        {
            Track track = _allTracks?.FirstOrDefault(item => item != null && item.Id == trackId);
            if (track != null) return track;
            try { return trackId > 0 ? _trackRepo.GetTrackById(trackId) : null; }
            catch { return null; }
        }

        private AEscolherParticipant ObterParticipanteRodada(int trackId, string origem)
        {
            var rodada = ObterRodadaAtivaAEscolher();
            if (rodada == null) return null;
            Track track = ObterTrackParaRodada(trackId);
            if (track == null)
            {
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado RodadaId=" + rodada.RoundId + " TrackId=" + trackId + " Motivo=TrackNaoResolvido Origem=" + origem);
                return null;
            }
            var participante = _roundStoreAEscolher.FindParticipant(_roundStateAEscolher, rodada.RoundId, track);
            if (participante == null)
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado RodadaId=" + rodada.RoundId + " TrackId=" + trackId + " Motivo=NAO_PARTICIPANTE Origem=" + origem);
            return participante;
        }

        private bool SalvarRodadasAvaliacaoAEscolher(string roundId)
        {
            try
            {
                if (!_roundStoreAEscolherDisponivel || _roundStateAEscolher == null)
                    throw new InvalidOperationException("Estado v2 indisponível nesta sessão.");
                _roundStoreAEscolher.SaveState(_roundStateAEscolher);
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Persistencia RodadaId=" + (roundId ?? "NENHUMA") + " Resultado=SUCESSO");
                return true;
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Persistencia RodadaId=" + (roundId ?? "NENHUMA") + " Resultado=FALHA Motivo=" + ex.GetType().Name);
                return false;
            }
        }

        private void SincronizarCicloAvaliacaoComPlaylist(IEnumerable<Track> tracks)
        {
            AtualizarMensagemPrevisaoAEscolher("TROCA_PLAYLIST");
        }

        private void RegistrarImportacaoNoCicloAvaliacao(IEnumerable<int> trackIds)
        {
            if (_roundStoreAEscolherCorrompido)
            {
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado Motivo=ESTADO_V2_INVALIDO Operacao=IMPORTACAO");
                return;
            }
            int[] ids = (trackIds ?? Enumerable.Empty<int>()).Where(id => id > 0).Distinct().ToArray();
            if (ids.Length == 0) return;

            var rodadaAtiva = ObterRodadaAtivaAEscolher();
            if (rodadaAtiva != null)
            {
                try
                {
                    int playlistId = ObterPlaylistAEscolherIdPersistida();
                    var idsSet = new HashSet<int>(ids);
                    var tracksImportados = _trackRepo.GetTracksByPlaylist(playlistId)
                        .Where(track => track != null && idsSet.Contains(track.Id)).ToList();
                    int adicionados = _roundStoreAEscolher.RegisterImportation(_roundStateAEscolher, rodadaAtiva.RoundId, tracksImportados, "SCANNER");
                    if (adicionados > 0)
                    {
                        rodadaAtiva.RecommendationSuspendedAfterImport = true;
                        bool salvo = SalvarRodadasAvaliacaoAEscolher(rodadaAtiva.RoundId);
                        LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Importacao RodadaId=" + rodadaAtiva.RoundId
                            + " NovosParticipantes=" + adicionados + " Persistido=" + salvo);
                        AtualizarMensagemPrevisaoAEscolher("IMPORTACAO");
                    }
                }
                catch (Exception ex)
                {
                    LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Falha RodadaId=" + rodadaAtiva.RoundId + " Motivo=Importacao_" + ex.GetType().Name);
                }
                return;
            }

            LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado Motivo=SEM_RODADA_ATIVA Operacao=IMPORTACAO Novos=" + ids.Length);
        }

        private bool RegistrarDecisaoAvaliacaoAEscolher(int trackId, bool? aprovada, string origem)
        {
            if (_roundStoreAEscolherCorrompido)
            {
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado TrackId=" + trackId + " Motivo=ESTADO_V2_INVALIDO Tipo=" + origem);
                return false;
            }
            if (trackId <= 0) return false;
            var rodadaAtiva = ObterRodadaAtivaAEscolher();
            if (rodadaAtiva != null)
            {
                var participante = ObterParticipanteRodada(trackId, origem);
                if (participante == null) return false;
                bool alterouV2 = aprovada == true
                    ? _roundStoreAEscolher.RegisterApproval(_roundStateAEscolher, rodadaAtiva.RoundId, participante.ParticipantId, origem)
                    : aprovada == false
                        ? _roundStoreAEscolher.RegisterRejection(_roundStateAEscolher, rodadaAtiva.RoundId, participante.ParticipantId, origem)
                        : _roundStoreAEscolher.RegisterEvaluation(_roundStateAEscolher, rodadaAtiva.RoundId, participante.ParticipantId, origem);
                bool persistiuV2 = !alterouV2 || SalvarRodadasAvaliacaoAEscolher(rodadaAtiva.RoundId);
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Decisao RodadaId=" + rodadaAtiva.RoundId
                    + " TrackId=" + trackId + " Tipo=" + origem + " Resultado="
                    + (persistiuV2 ? (alterouV2 ? "REGISTRADA" : "JA_REGISTRADA") : "FALHA_PERSISTENCIA"));
                if (persistiuV2) AtualizarMensagemPrevisaoAEscolher(origem);
                return alterouV2 && persistiuV2;
            }
            LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado TrackId=" + trackId + " Motivo=SEM_RODADA_ATIVA Tipo=" + origem);
            return false;
        }

        private void AtualizarMensagemPrevisaoAEscolher(string origem)
        {
            if (IsDisposed || Disposing || _lblRecomendacaoImportarBanda == null || _lblRecomendacaoImportarBanda.IsDisposed)
                return;
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => AtualizarMensagemPrevisaoAEscolher(origem)));
                return;
            }

            if (_roundStoreAEscolherCorrompido)
            {
                DefinirVisibilidadeRecomendacaoAEscolher(false, "V2_INVALIDO");
                AtualizarIndicadoresAvaliacaoAEscolher(true);
                RegistrarLogPrevisao("DiagnosticoRecomendacao", "RodadaAtiva=INDETERMINADA RodadaId=INDETERMINADO Total=INDETERMINADO Avaliadas=INDETERMINADO Aprovadas=INDETERMINADO Restantes=INDETERMINADO Previsao=INDETERMINADA SuspensaAposImportacao=INDETERMINADO CondicaoMinimoAvaliado=False CondicaoAprovadasMenorCinco=False CondicaoPrevisaoMenorCinco=False RecomendacaoDeveriaAparecer=False ControleVisible=" + (_lblRecomendacaoImportarBanda?.Visible == true) + " MotivoOcultacao=ERRO_PERSISTENCIA");
                return;
            }

            var rodadaV2 = ObterRodadaAtivaAEscolher();
            if (rodadaV2 != null)
            {
                int totalV2 = rodadaV2.Participants.Count;
                int avaliadasV2 = rodadaV2.Participants.Count(participante => participante.Evaluated);
                int aprovadasV2 = rodadaV2.Participants.Count(participante => participante.Approved);
                int restantesV2 = Math.Max(0, totalV2 - avaliadasV2);
                double taxaV2 = avaliadasV2 == 0 ? 0 : aprovadasV2 / (double)avaliadasV2;
                double previsaoV2 = avaliadasV2 == 0 ? 0 : aprovadasV2 + taxaV2 * restantesV2;
                bool emAEscolherV2 = ListaVisualAtualEhAEscolher();
                bool mostrarV2 = emAEscolherV2 && avaliadasV2 >= 3 && aprovadasV2 < 5
                    && previsaoV2 < 5 && !rodadaV2.RecommendationSuspendedAfterImport;
                LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Previsao RodadaId=" + rodadaV2.RoundId
                    + " Total=" + totalV2 + " Avaliadas=" + avaliadasV2 + " Aprovadas=" + aprovadasV2
                    + " Restantes=" + restantesV2 + " Previsao=" + previsaoV2.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)
                    + " RecomendacaoVisivel=" + mostrarV2 + " Origem=" + origem);
                DefinirVisibilidadeRecomendacaoAEscolher(mostrarV2, "RODADA_V2");
                AtualizarIndicadoresAvaliacaoAEscolher(true);
                string motivoOcultacao = !emAEscolherV2 ? "FORA_DA_AESCOLHER"
                    : rodadaV2.RecommendationSuspendedAfterImport ? "SUSPENSA_APOS_IMPORTACAO"
                    : avaliadasV2 < 3 ? "AVALIADAS_INSUFICIENTES"
                    : aprovadasV2 >= 5 ? "META_ATINGIDA"
                    : previsaoV2 >= 5 ? "PREVISAO_IGUAL_OU_SUPERIOR_A_5"
                    : "NENHUM";
                RegistrarLogPrevisao("DiagnosticoRecomendacao", "RodadaAtiva=True RodadaId=" + rodadaV2.RoundId
                    + " Total=" + totalV2 + " Avaliadas=" + avaliadasV2 + " Aprovadas=" + aprovadasV2
                    + " Restantes=" + restantesV2 + " Previsao=" + previsaoV2.ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture)
                    + " SuspensaAposImportacao=" + rodadaV2.RecommendationSuspendedAfterImport
                    + " CondicaoMinimoAvaliado=" + (avaliadasV2 >= 3)
                    + " CondicaoAprovadasMenorCinco=" + (aprovadasV2 < 5)
                    + " CondicaoPrevisaoMenorCinco=" + (previsaoV2 < 5)
                    + " RecomendacaoDeveriaAparecer=" + mostrarV2
                    + " ControleVisible=" + (_lblRecomendacaoImportarBanda?.Visible == true)
                    + " MotivoOcultacao=" + motivoOcultacao + " Origem=" + origem);
                return;
            }

            DefinirVisibilidadeRecomendacaoAEscolher(false, "SEM_RODADA_ATIVA");
            if (_lblEstadoRodadaAEscolher != null && !_roundStoreAEscolherCorrompido)
                _lblEstadoRodadaAEscolher.Text = "Para receber a recomendação, inicie uma NOVA SELEÇÃO.";
            LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=SemRodadaAtiva Origem=" + origem);
            AtualizarIndicadoresAvaliacaoAEscolher(true);
            RegistrarLogPrevisao("DiagnosticoRecomendacao", "RodadaAtiva=False RodadaId=NENHUMA Total=NA Avaliadas=NA Aprovadas=NA Restantes=NA Previsao=NA SuspensaAposImportacao=NA CondicaoMinimoAvaliado=False CondicaoAprovadasMenorCinco=False CondicaoPrevisaoMenorCinco=False RecomendacaoDeveriaAparecer=False ControleVisible=" + (_lblRecomendacaoImportarBanda?.Visible == true) + " MotivoOcultacao=" + (ListaVisualAtualEhAEscolher() ? "SEM_RODADA_ATIVA" : "FORA_DA_AESCOLHER") + " Origem=" + origem);
            return;
        }

        private void DefinirVisibilidadeRecomendacaoAEscolher(bool mostrar, string motivo)
        {
            if (_lblRecomendacaoImportarBanda == null || _lblRecomendacaoImportarBanda.IsDisposed) return;
            bool estavaVisivel = _lblRecomendacaoImportarBanda.Visible;
            _lblRecomendacaoImportarBanda.Visible = mostrar;
            if (pnlHeader != null)
                pnlHeader.Height = mostrar || ListaVisualAtualEhAEscolher() ? 84 : 64;
            if (estavaVisivel != mostrar)
                RegistrarLogPrevisao("Mensagem", "Acao=" + (mostrar ? "MOSTRAR" : "OCULTAR") + " Motivo=" + motivo);
            RegistrarLogPrevisao("AtualizacaoVisual", "PlaylistAtualId=" + _currentPlaylistId
                + " PlayerState=" + (_player?.IsPlaying == true ? "PLAYING" : (_player?.IsPaused == true ? "PAUSED" : "STOPPED"))
                + " MensagemVisivel=" + _lblRecomendacaoImportarBanda.Visible);
        }

        private void RegistrarAprovacaoSePersistida(int trackId, string origem)
        {
            try
            {
                int playlistAEscolherId = ObterPlaylistAEscolherIdPersistida();
                if (playlistAEscolherId <= 0)
                    throw new InvalidOperationException("Playlist AEscolher não identificada para validar a associação.");

                bool temPlaylistNormal = _trackRepo.GetPlaylistsNormaisByMusicaId(trackId, playlistAEscolherId).Count > 0;
                long geracaoAtual = _player?.CurrentPlaybackTrackId == trackId
                    ? _player.PlaybackGeneration
                    : -1;
                if (geracaoAtual >= 0)
                    DefinirElegibilidadeAviso30s(trackId, geracaoAtual, !temPlaylistNormal);

                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=CopiaConcluida TrackId={trackId} VinculoPersistido={temPlaylistNormal} Origem={origem}");
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=AprovacaoDetectada TrackId={trackId} Origem={origem} PossuiPlaylistNormal={temPlaylistNormal}");
                if (temPlaylistNormal)
                {
                    if (_player?.CurrentPlaybackTrackId == trackId && ListaAtualEhAEscolher())
                    {
                        if (_trackIdAvisoAEscolher30s == trackId || _contextoJanelaAvisoAEscolher30s?.TrackId == trackId)
                            CancelarAvisoAEscolher30s("MUSICA_ESCOLHIDA");
                        else
                        {
                            _segundosEfetivosAvisoAEscolher30s = 0;
                            _trackIdAvisoAEscolher30s = null;
                            _geracaoAvisoAEscolher30s = -1;
                        }
                        _avisoAEscolher30sSuspenso = false;
                        _ultimoTickAvisoAEscolher30s = Stopwatch.GetTimestamp();
                        LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=ContagemCancelada TrackId={trackId} Motivo=MUSICA_ESCOLHIDA");
                    }

                    if (ObterRodadaAtivaAEscolher() != null)
                        RegistrarDecisaoAvaliacaoAEscolher(trackId, true, origem);
                    else if (_musicasNoCicloAvaliacaoAEscolher.Contains(trackId))
                        RegistrarDecisaoAvaliacaoAEscolher(trackId, true, origem);
                }
                else
                {
                    LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=ElegibilidadeRestaurada TrackId={trackId} Motivo=SemVinculoPersistido");
                }
            }
            catch (Exception ex)
            {
                long geracaoAtual = _player?.CurrentPlaybackTrackId == trackId ? _player.PlaybackGeneration : -1;
                if (geracaoAtual >= 0)
                    DefinirElegibilidadeAviso30s(trackId, geracaoAtual, false);
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=Falha Etapa=ConfirmarElegibilidade TrackId={trackId} Motivo={ex.GetType().Name}:{ex.Message}");
                RegistrarLogPrevisao("Falha", "Etapa=ConfirmarAprovacao TrackId=" + trackId + " Motivo=" + ex.GetType().Name);
            }
        }

        private int ObterPlaylistAEscolherIdPersistida()
        {
            try
            {
                Playlist playlist = _trackRepo?.GetAllPlaylists()
                    .FirstOrDefault(item => item != null && EhPlaylistAEscolher(item.Name));
                return playlist?.Id ?? _playlistIdAEscolherCiclo;
            }
            catch
            {
                return _playlistIdAEscolherCiclo;
            }
        }

        private void DefinirElegibilidadeAviso30s(int trackId, long geracao, bool avisoPermitido)
        {
            _trackIdElegibilidadeAviso30s = trackId;
            _geracaoElegibilidadeAviso30s = geracao;
            _avisoPermitidoTrackAtual = avisoPermitido;
        }

        private bool ListaAtualEhAEscolher()
        {
            if (_listaTemporariaPaisAtiva)
                return false;

            try
            {
                if (_trackRepo != null && _currentPlaylistId > 0)
                {
                    string nomeLista = _trackRepo.GetPlaylistName(_currentPlaylistId);
                    if (!string.IsNullOrWhiteSpace(nomeLista) &&
                        nomeLista.Trim().Equals("AESCOLHER", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch
            {
            }

            return lblPlaylistTitle != null &&
                   !string.IsNullOrWhiteSpace(lblPlaylistTitle.Text) &&
                   lblPlaylistTitle.Text.Trim().Equals("AESCOLHER", StringComparison.OrdinalIgnoreCase);
        }

        private bool TentarLerContextoReproducaoSalvo(out int listaId, out int musicaId,
            out long posicaoMs, out bool estavaTocando)
        {
            listaId = 0;
            musicaId = 0;
            posicaoMs = 0;
            estavaTocando = false;

            try
            {
                listaId = _iniService.ReadInt("UltimaReproducao", "ListaId", 0);
                musicaId = _iniService.ReadInt("UltimaReproducao", "MusicaId", 0);
                long.TryParse(_iniService.Read("UltimaReproducao", "PosicaoMs", "0"), out posicaoMs);
                if (posicaoMs < 0)
                    posicaoMs = 0;

                estavaTocando = string.Equals(
                    _iniService.Read("UltimaReproducao", "EstavaTocando", "false"),
                    "true",
                    StringComparison.OrdinalIgnoreCase);

                return listaId > 0 && musicaId > 0;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[RESTORE] Falha ao ler contexto salvo: " + ex.Message);
                return false;
            }
        }

        private void InicializarReproducaoInicial()
        {
            try
            {
                InicializarReproducaoInicialCore();
            }
            finally
            {
                _startupPlaylistResolvido = true;
            }
        }

        private void InicializarReproducaoInicialCore()
        {
            bool programacaoAtiva = _player != null && _player.ProgramacaoAtiva;
            int ultimaPlaylistNormalSalva = _iniService.ReadInt("UltimaReproducao", "PlaylistNormalOrigem", 0);
            if (ultimaPlaylistNormalSalva > 0 && ObterPlaylistNormalPorId(ultimaPlaylistNormalSalva) != null)
                _ultimaPlaylistNormalId = ultimaPlaylistNormalSalva;
            else if (_ultimaPlaylistNormalId <= 0)
                _ultimaPlaylistNormalId = _iniService.ReadInt("Player", "LastNormalPlaylistId", 0);
            LogService.GravarEventoDiagnostico($"[STARTUP-AUTOPLAY] Evento=Inicio ProgramacaoAtiva={programacaoAtiva}");
            int? listaProgramadaAgora = null;
            if (programacaoAtiva)
            {
                try
                {
                    listaProgramadaAgora = _player.ObterPlaylistProgramadaAtual();
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[STARTUP-PLAYLIST] Evento=FalhaConsultaProgramacao Motivo=" + ex.Message);
                }
            }

            int listaSalva;
            int musicaSalva;
            long posicaoSalvaMs;
            bool estavaTocando;
            bool contextoSalvoValido = TentarLerContextoReproducaoSalvo(
                out listaSalva,
                out musicaSalva,
                out posicaoSalvaMs,
                out estavaTocando);
            bool marcadorAEscolher = bool.TryParse(
                _iniService.Read("UltimaReproducao", "AEscolherFechamentoValido", "false"),
                out bool aEscolherFechamentoValido) && aEscolherFechamentoValido;
            bool programacaoAtivaFechamento = bool.TryParse(
                _iniService.Read("UltimaReproducao", "ProgramacaoAtivaFechamento", "false"),
                out bool programacaoFechamento) && programacaoFechamento;
            int programacaoPlaylistFechamento = _iniService.ReadInt("UltimaReproducao", "ProgramacaoPlaylistFechamento", 0);
            LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=ContextoLido PlaylistId={listaSalva} TrackId={musicaSalva} PosicaoMs={posicaoSalvaMs} EstavaTocando={estavaTocando} MarcadorAEscolher={marcadorAEscolher}");
            Debug.WriteLine($"[RESTORE-STARTUP] Evento=Leitura ListaSalva={listaSalva} TrackSalvo={musicaSalva} PosicaoMs={posicaoSalvaMs} EstavaTocando={estavaTocando} ContextoValido={contextoSalvoValido}");
            if (contextoSalvoValido && EhPlaylistAEscolher(_trackRepo.GetPlaylistName(listaSalva)))
                Debug.WriteLine("[STARTUP-PLAYLIST] Evento=BloqueioAEscolher Origem=PrioridadeAntiga Motivo=StartupNaoPermiteAEscolher");
            Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=Inicio ProgramacaoAtiva={programacaoAtiva} ListaSalvaId={listaSalva} ListaProgramadaId={listaProgramadaAgora?.ToString() ?? "null"}");

            Playlist destino = null;
            string motivoDestino;
            if (programacaoAtiva && listaProgramadaAgora.HasValue)
            {
                Playlist programada = ObterPlaylistNormalPorId(listaProgramadaAgora.Value);
                if (programada != null)
                {
                    destino = programada;
                    motivoDestino = "PROGRAMACAO";
                }
                else
                {
                    Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=BloqueioAEscolher Origem=Programacao Motivo=DestinoInvalidoOuAEscolher PlaylistId={listaProgramadaAgora.Value}");
                    destino = ObterPlaylistNormalFallback(listaSalva);
                    motivoDestino = "FALLBACK_NORMAL_PROGRAMACAO_INVALIDA";
                }
            }
            else
            {
                destino = ObterPlaylistNormalFallback(listaSalva);
                motivoDestino = programacaoAtiva ? "FALLBACK_PROGRAMACAO_SEM_LISTA" : "ULTIMA_LISTA_NORMAL";
            }

            Playlist playlistAEscolher = _trackRepo.GetAllPlaylists()
                .FirstOrDefault(playlist => playlist != null && EhPlaylistAEscolher(playlist.Name));
            bool contextoAEscolherValido = marcadorAEscolher
                && contextoSalvoValido
                && estavaTocando
                && playlistAEscolher != null
                && listaSalva == playlistAEscolher.Id
                && musicaSalva > 0;
            bool programacaoPermiteRetomadaAEscolher = !programacaoAtiva
                || (programacaoAtivaFechamento
                    && programacaoPlaylistFechamento > 0
                    && listaProgramadaAgora.HasValue
                    && programacaoPlaylistFechamento == listaProgramadaAgora.Value);
            bool programacaoMudou = programacaoAtiva
                && (!programacaoAtivaFechamento
                    || !listaProgramadaAgora.HasValue
                    || programacaoPlaylistFechamento != listaProgramadaAgora.Value);
            LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=ComparacaoProgramacao PlaylistFechamento={programacaoPlaylistFechamento} PlaylistAbertura={listaProgramadaAgora?.ToString() ?? "OFF"} Mudou={programacaoMudou}");
            LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=VerificarStartup ContextoAEscolherValido={contextoAEscolherValido} ProgramacaoNoFechamento={programacaoPlaylistFechamento} ProgramacaoAtivaNoFechamento={programacaoAtivaFechamento} ProgramacaoAtual={listaProgramadaAgora?.ToString() ?? "OFF"}");

            bool retomadaAEscolherAplicada = false;
            if (contextoAEscolherValido && programacaoPermiteRetomadaAEscolher)
            {
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Decisao Destino=AESCOLHER Motivo={(programacaoAtiva ? "PROGRAMACAO_SEM_MUDANCA" : "PROGRAMACAO_OFF")} TrackId={musicaSalva}");
                retomadaAEscolherAplicada = TentarRetomarAEscolherNoStartup(
                    playlistAEscolher.Id,
                    musicaSalva,
                    posicaoSalvaMs);
                if (retomadaAEscolherAplicada)
                {
                    destino = playlistAEscolher;
                    motivoDestino = "RETOMADA_AESCOLHER";
                }
            }
            else if (contextoAEscolherValido)
            {
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Decisao Destino=PROGRAMACAO Motivo=PROGRAMACAO_MUDOU ProgramacaoNoFechamento={programacaoPlaylistFechamento} ProgramacaoAtual={listaProgramadaAgora?.ToString() ?? "null"}");
            }

            if (destino == null && !retomadaAEscolherAplicada)
            {
                _restauracaoInicialJaTentada = true;
                _restauracaoInicialProtecaoAtiva = false;
                string motivo = "Nenhuma playlist normal válida foi encontrada; AEscolher não será aberta automaticamente.";
                lblStatus.Text = motivo;
                lblStatus.ForeColor = Color.Orange;
                Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=Falha Motivo=SemPlaylistNormal ProgramacaoAtiva={programacaoAtiva}");
                MessageBox.Show(this, motivo, "Inicialização do XP3", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            bool listaSalvaEhNormal = contextoSalvoValido && ObterPlaylistNormalPorId(listaSalva) != null;
            bool podeRetomar = !retomadaAEscolherAplicada && listaSalvaEhNormal
                && listaSalva == destino.Id
                && (!programacaoAtiva || (listaProgramadaAgora.HasValue && listaProgramadaAgora.Value == listaSalva));
            Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=Decisao DestinoPlaylistId={destino.Id} Motivo={motivoDestino} RetomarContexto={podeRetomar}");
            LogService.GravarEventoDiagnostico($"[STARTUP-AUTOPLAY] Evento=PlaylistSelecionada PlaylistId={destino.Id} Motivo={motivoDestino} RetomarContexto={podeRetomar || retomadaAEscolherAplicada}");
            if (!retomadaAEscolherAplicada)
                _iniService.Write("Player", "LastPlaylistId", destino.Id.ToString());

            if (retomadaAEscolherAplicada)
            {
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Resultado PlaylistAtualId={_currentPlaylistId} TrackIdAtual={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} EstadoPlayer={(_player?.IsPlaying == true ? "PLAYING" : "STOPPED")}");
            }
            else if (podeRetomar)
            {
                LoadPlaylist(destino.Id, true, musicaSalva, true);
                SelecionarPlaylistLateralPorId(destino.Id);
                if (_restauracaoInicialAplicada)
                {
                    Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=Retomada TrackId={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} PosicaoMs={_player?.CurrentTime.TotalMilliseconds:0}");
                    LogService.GravarEventoDiagnostico($"[STARTUP-AUTOPLAY] Evento=Contexto TrackId={musicaSalva} PosicaoMs={posicaoSalvaMs} EstadoSalvo={(estavaTocando ? "PLAYING" : "PAUSED")} RetomadaValida=True");
                }
                else
                {
                    Debug.WriteLine("[STARTUP-PLAYLIST] Evento=FalhaRetomada Motivo=ContextoNaoAplicado; iniciando fluxo normal");
                    LogService.GravarEventoDiagnostico($"[STARTUP-AUTOPLAY] Evento=Contexto TrackId={musicaSalva} PosicaoMs={posicaoSalvaMs} EstadoSalvo={(estavaTocando ? "PLAYING" : "PAUSED")} RetomadaValida=False");
                    IniciarFallbackInicialAposFalhaRetomada("MesmaListaSemRetomada");
                }
            }
            else
            {
                _restauracaoInicialJaTentada = true;
                _restauracaoInicialProtecaoAtiva = false;
                LoadPlaylist(destino.Id, true, null, true);
                SelecionarPlaylistLateralPorId(destino.Id);
                if (_allTracks != null && _allTracks.Count > 0 && _player != null)
                {
                    LogService.GravarEventoDiagnostico($"[STARTUP-AUTOPLAY] Evento=Tentativa PlaylistId={destino.Id} TrackId={_allTracks[0].Id} Indice=0 Modo=NOVO_INICIO");
                    _player.PlayAutomatico(0);
                }
            }

            int? trackFinal = _player?.CurrentPlaybackTrackId;
            if (_allTracks == null || _allTracks.Count == 0)
                LogService.GravarEventoDiagnostico($"[STARTUP-AUTOPLAY] Evento=SemFaixas PlaylistId={_currentPlaylistId} Motivo=PlaylistSemFaixasCarregadas");
            if (_player != null && trackFinal.HasValue && !_player.IsPlaying)
                _player.EnsureStartupPlayback(trackFinal.Value);

            bool sucesso = _player != null && _player.IsPlaying && trackFinal.HasValue
                && _player.CurrentPlaybackTrackId == trackFinal
                && _player.CurrentTrack?.Id == trackFinal;
            LogService.GravarEventoDiagnostico(sucesso
                ? $"[STARTUP-AUTOPLAY] Evento=Resultado Sucesso=True PlaylistId={_currentPlaylistId} TrackId={_player.CurrentPlaybackTrackId} EstadoFinal=PLAYING"
                : $"[STARTUP-AUTOPLAY] Evento=Falha Etapa=Resultado PlaylistId={_currentPlaylistId} TrackId={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} Motivo=NenhumaReproducaoAtiva");
            Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=Resultado PlaylistAtualId={_currentPlaylistId} TrackExecutado={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} Motivo={motivoDestino}");
            LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=StartupConcluido PlaylistAtualId={_currentPlaylistId} TrackId={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} PosicaoMs={(_player == null ? 0 : (long)_player.CurrentTime.TotalMilliseconds)} EstadoPlayer={(_player?.IsPlaying == true ? "PLAYING" : (_player?.IsPaused == true ? "PAUSED" : "STOPPED"))}");

            if (!sucesso && _allTracks != null && _allTracks.Count > 0)
            {
                lblStatus.Text = "A playlist foi carregada, mas nenhuma música conseguiu iniciar. Consulte o VER LOG.";
                lblStatus.ForeColor = Color.Orange;
                MessageBox.Show(this, lblStatus.Text, "Inicialização do XP3", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void IniciarFallbackInicialAposFalhaRetomada(string motivo)
        {
            if (_restauracaoInicialAplicada)
                return;

            _restauracaoInicialJaTentada = true;
            _restauracaoInicialProtecaoAtiva = false;
            _restauracaoInicialEmAndamento = false;

            Debug.WriteLine($"[RESTORE] Decisao=FALLBACK_NORMAL Motivo={motivo} Lista={_currentPlaylistId} Faixas={_allTracks?.Count ?? 0}");
            if (_player != null && _allTracks != null && _allTracks.Count > 0)
                _player.PlayAutomatico(0);
        }

        private bool TentarRetomarAEscolherNoStartup(int playlistId, int trackIdSalvo, long posicaoSalvaMs)
        {
            _restauracaoInicialJaTentada = true;
            _restauracaoInicialEmAndamento = true;
            _restauracaoInicialAplicada = false;
            _restauracaoInicialProtecaoAtiva = false;
            _modoEscolhaAtivo = true;
            _aEscolherIniciadaNestaExecucao = true;

            try
            {
                LoadPlaylist(playlistId, true, null, true);
                SelecionarPlaylistLateralPorId(playlistId);
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=PlaylistCarregada PlaylistId={_currentPlaylistId} Quantidade={_allTracks?.Count ?? 0}");
                if (_currentPlaylistId != playlistId || _allTracks == null || _allTracks.Count == 0 || _player == null)
                {
                    LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Falha Etapa=CarregarPlaylist PlaylistId={playlistId} Motivo=ListaVaziaOuPlayerIndisponivel");
                    return false;
                }

                int indiceSalvo = _allTracks.FindIndex(track => track != null && track.Id == trackIdSalvo);
                Track trackSalvo = indiceSalvo >= 0 ? _allTracks[indiceSalvo] : null;
                bool arquivoSalvoExiste = trackSalvo != null && !string.IsNullOrWhiteSpace(trackSalvo.FilePath) && File.Exists(trackSalvo.FilePath);
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=FaixaLocalizada TrackId={trackIdSalvo} Encontrada={trackSalvo != null} ArquivoExiste={arquivoSalvoExiste} Indice={indiceSalvo}");
                if (arquivoSalvoExiste)
                {
                    long posicaoAplicadaMs = Math.Max(0, posicaoSalvaMs);
                    if (trackSalvo.Duration > TimeSpan.Zero && posicaoAplicadaMs >= trackSalvo.Duration.TotalMilliseconds)
                    {
                        LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Falha Etapa=ValidarPosicao TrackId={trackIdSalvo} PosicaoMs={posicaoSalvaMs} Motivo=PosicaoForaDaDuracao;TentandoInicioDaMesmaFaixa");
                        posicaoAplicadaMs = 0;
                    }

                    LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=RetomarFaixa TrackId={trackIdSalvo} PosicaoSolicitadaMs={posicaoSalvaMs}");
                    bool iniciou = _player.ResumeContextFromTrackId(
                        trackIdSalvo,
                        TimeSpan.FromMilliseconds(posicaoAplicadaMs),
                        true);
                    LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Seek TrackId={trackIdSalvo} SolicitadaMs={posicaoAplicadaMs} Iniciou={iniciou} ObtidaMs={(long)_player.CurrentTime.TotalMilliseconds}");
                    if (iniciou && !_player.IsPlaying)
                        _player.EnsureStartupPlayback(trackIdSalvo);

                    if (_player.IsPlaying && _player.CurrentPlaybackTrackId == trackIdSalvo && _player.CurrentTrack?.Id == trackIdSalvo)
                    {
                        _restauracaoInicialAplicada = true;
                        _restauracaoInicialProtecaoAtiva = true;
                        _ignorarAutoScrollMusicaAtualNaPrimeiraAtivacao = true;
                        _musicaAnterior = trackSalvo;
                        _contextoProgramacao.PossuiEstado = false;
                        SalvarContextoAtual(_contextoEscolha);
                        AtualizarInterfaceAposRestaurarContexto(trackSalvo);
                        if (lvTracks != null && indiceSalvo >= 0 && indiceSalvo < lvTracks.VirtualListSize)
                        {
                            lvTracks.SelectedIndices.Clear();
                            lvTracks.SelectedIndices.Add(indiceSalvo);
                            GarantirMusicaVisivelNaGrid(indiceSalvo);
                        }
                        _modoEscolhaAtivo = true;
                        _aEscolherIniciadaNestaExecucao = true;
                        AtualizarVisibilidadeModoEscolha();
                        LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Autoplay TrackId={trackIdSalvo} EstadoFinal={(_player.IsPlaying ? "PLAYING" : (_player.IsPaused ? "PAUSED" : "STOPPED"))}");
                        LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Resultado PlaylistAtualId={_currentPlaylistId} TrackIdAtual={_player.CurrentPlaybackTrackId} PosicaoSolicitadaMs={posicaoSalvaMs} PosicaoObtidaMs={(long)_player.CurrentTime.TotalMilliseconds} EstadoPlayer=PLAYING");
                        return true;
                    }

                    LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Falha Etapa=RetomarFaixa TrackId={trackIdSalvo} Motivo=PlayerNaoIniciouFaixaSolicitada");
                }
                else
                {
                    LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Falha Etapa=ValidarFaixa TrackId={trackIdSalvo} ExisteNaLista={trackSalvo != null} ArquivoExiste={arquivoSalvoExiste} Motivo=FaixaSalvaIndisponivel");
                }

                foreach (var candidato in _allTracks.Select((track, index) => new { track, index }))
                {
                    if (candidato.track == null || candidato.track.Id == trackIdSalvo
                        || string.IsNullOrWhiteSpace(candidato.track.FilePath)
                        || !File.Exists(candidato.track.FilePath))
                        continue;

                    if (_player.PlayFromBeginning(candidato.index)
                        && _player.IsPlaying
                        && _player.CurrentPlaybackTrackId == candidato.track.Id)
                    {
                        int idx = candidato.index;
                        _restauracaoInicialAplicada = true;
                        _restauracaoInicialProtecaoAtiva = true;
                        _ignorarAutoScrollMusicaAtualNaPrimeiraAtivacao = true;
                        _musicaAnterior = candidato.track;
                        _contextoProgramacao.PossuiEstado = false;
                        SalvarContextoAtual(_contextoEscolha);
                        AtualizarInterfaceAposRestaurarContexto(candidato.track);
                        if (lvTracks != null && idx >= 0 && idx < lvTracks.VirtualListSize)
                            lvTracks.SelectedIndices.Add(idx);
                        _modoEscolhaAtivo = true;
                        _aEscolherIniciadaNestaExecucao = true;
                        AtualizarVisibilidadeModoEscolha();
                        LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=RetomarFaixa TrackId={candidato.track.Id} PosicaoSolicitadaMs=0 Motivo=FallbackFaixaSalvaIndisponivel");
                        LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Resultado PlaylistAtualId={_currentPlaylistId} TrackIdAtual={_player.CurrentPlaybackTrackId} PosicaoObtidaMs={(long)_player.CurrentTime.TotalMilliseconds} EstadoPlayer=PLAYING Motivo=FallbackNaAEscolher");
                        return true;
                    }
                }

                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Falha Etapa=FallbackAEscolher PlaylistId={playlistId} Motivo=NenhumaFaixaReproduzivel");
                return false;
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Falha Etapa=RetomadaAEscolher Motivo={ex.GetType().Name}:{ex.Message}");
                return false;
            }
            finally
            {
                _restauracaoInicialEmAndamento = false;
                if (!_restauracaoInicialAplicada)
                {
                    _modoEscolhaAtivo = false;
                    _aEscolherIniciadaNestaExecucao = false;
                    _restauracaoInicialProtecaoAtiva = false;
                }
            }
        }

        private Playlist ObterPlaylistNormalPorId(int playlistId)
        {
            try
            {
                if (playlistId <= 0)
                    return null;
                Playlist playlist = _trackRepo.GetAllPlaylists()
                    .FirstOrDefault(item => item.Id == playlistId);
                return playlist != null && !EhPlaylistAEscolher(playlist.Name) ? playlist : null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=FalhaValidarPlaylist PlaylistId={playlistId} Motivo={ex.Message}");
                return null;
            }
        }

        private Playlist ObterPlaylistNormalFallback(int listaSalva)
        {
            try
            {
                int ultimaListaNormal = _iniService.ReadInt("Player", "LastNormalPlaylistId", 0);
                int ultimaLista = _iniService.ReadInt("Player", "LastPlaylistId", 1);
                int[] candidatos = new[] { ultimaListaNormal, ultimaLista, listaSalva, 1, _ultimaPlaylistNormalId }
                    .Where(id => id > 0)
                    .Distinct()
                    .ToArray();

                foreach (int id in candidatos)
                {
                    Playlist playlist = ObterPlaylistNormalPorId(id);
                    if (playlist != null)
                        return playlist;
                }

                return _trackRepo.GetAllPlaylists()
                    .Where(playlist => playlist != null && !EhPlaylistAEscolher(playlist.Name))
                    .OrderBy(playlist => playlist.Id)
                    .FirstOrDefault();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[STARTUP-PLAYLIST] Evento=FalhaResolverFallback Motivo=" + ex.Message);
                return null;
            }
        }

        private void AtualizarStatusCue()
        {
            AtualizarIndicadoresAvaliacaoAEscolher(true);
            if (!ListaAtualEhAEscolher() && _lblRecomendacaoImportarBanda != null
                && !_lblRecomendacaoImportarBanda.IsDisposed && _lblRecomendacaoImportarBanda.Visible)
                DefinirVisibilidadeRecomendacaoAEscolher(false, "FORA_AESCOLHER");

            if (lblStatusCue == null || lblStatusCue.IsDisposed)
            {
                return;
            }

            bool estaNaAEscolher = ListaAtualEhAEscolher();
            bool mostrarAprovadas = estaNaAEscolher && _contadorAprovadasDia > 0;
            _statusAprovadasHojeVisivel = mostrarAprovadas;
            string contador = mostrarAprovadas ? $"Aprovadas Hoje: {_contadorAprovadasDia}" : string.Empty;
            var partes = new List<string>();

            if (!string.IsNullOrWhiteSpace(_statusAutoCueAtual))
            {
                partes.Add(_statusAutoCueAtual);
            }

            if (!string.IsNullOrWhiteSpace(_statusVolumeNormalizacao))
            {
                partes.Add(_statusVolumeNormalizacao);
            }

            if (!string.IsNullOrWhiteSpace(contador))
            {
                partes.Add(contador);
            }

            if (partes.Count == 0)
            {
                lblStatusCue.Text = string.Empty;
                lblStatusCue.Visible = false;
                AtualizarVisibilidadeModoEscolha();
                return;
            }

            lblStatusCue.Text = string.Join(" | ", partes);
            lblStatusCue.Visible = true;
            lblStatusCue.BringToFront();
            AtualizarVisibilidadeModoEscolha();
        }

        private void Player_StatusVolumeChanged(string status)
        {
            if (IsDisposed || Disposing || lblStatusCue == null || lblStatusCue.IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(() => Player_StatusVolumeChanged(status)));
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL ERRO] UI BeginInvoke StatusVolumeChanged: {ex}");
                }

                return;
            }

            try
            {
                _statusVolumeNormalizacao = string.IsNullOrWhiteSpace(status) ? string.Empty : status.Trim();
                AtualizarStatusCue();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[NORM/MAXVOL ERRO] UI StatusVolumeChanged: {ex}");
            }
        }

        private Button CriarBotaoLateral(string texto, Color corFundo)
        {
            Button btn = new Button();
            // NÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o definimos o Parent aqui, pois definimos lÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ em cima
            btn.Dock = DockStyle.Bottom; // Cola no fundo do painel de botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes
            btn.Height = 40;
            btn.Text = texto;
            btn.BackColor = corFundo;
            btn.FlatStyle = FlatStyle.Flat;

            // Vamos usar Margins no Dock? NÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o funciona bem.
            // O melhor ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© adicionar um painel "spacer" transparente entre eles.
            Panel spacer = new Panel();
            spacer.Height = 10;
            spacer.Dock = DockStyle.Bottom;
            spacer.BackColor = Color.Transparent;

            // Retornamos o botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o. O Spacer adicionamos manualmente no fluxo se precisar,
            // mas o jeito mais fÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡cil ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© o botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ vir com o spacer atrelado?
            // Vamos simplificar: Apenas retorne o botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o e deixe o Dock cuidar.
            // Para dar espaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§o, usamos um 'Hack' simples: Dock Padding.

            // VERSÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O SIMPLIFICADA QUE FUNCIONA:
            btn.FlatAppearance.BorderSize = 0;

            // Cria um painel container para cada botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o para dar o espaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§amento (margin)
            // Isso ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© a forma mais robusta de dar margem em Dock.Bottom
            /* Mas para nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o complicar seu cÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³digo atual, use o spacer que jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ tÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â­nhamos: */

            return btn;
        }

        private void Inicial_Activated(object sender, EventArgs e)
        {
            AjustarGridParaMusicaAtualAoGanharFoco();
        }

        private void AjustarGridParaMusicaAtualAoGanharFoco()
        {
            if (lvTracks == null || !lvTracks.IsHandleCreated)
                return;

            if (_allTracks == null || _allTracks.Count == 0)
                return;

            var trackAtual = _player?.CurrentTrack;
            if (trackAtual == null)
                return;

            int index = _allTracks.FindIndex(t => t.Id == trackAtual.Id);
            if (index < 0 || index >= _allTracks.Count)
                return;

            int primeiroVisivel = lvTracks.TopItem != null ? lvTracks.TopItem.Index : 0;
            int itemHeight = lvTracks.Font != null ? lvTracks.Font.Height : 16;
            if (itemHeight <= 0)
                itemHeight = 16;

            int linhasVisiveis = Math.Max(1, lvTracks.ClientSize.Height / itemHeight);
            int ultimoVisivel = primeiroVisivel + linhasVisiveis - 1;

            if (index >= primeiroVisivel && index <= ultimoVisivel)
                return;

            RolarGridParaIndiceComoPrimeiro(index);
        }

        private void RolarGridParaIndiceComoPrimeiro(int index)
        {
            if (lvTracks == null || !lvTracks.IsHandleCreated || index < 0 || index >= lvTracks.VirtualListSize)
                return;

            try
            {
                if (lvTracks.Items.Count > index)
                {
                    lvTracks.TopItem = lvTracks.Items[index];
                }
                else
                {
                    lvTracks.EnsureVisible(index);
                }
            }
            catch
            {
                try { lvTracks.EnsureVisible(index); } catch { }
            }

            lvTracks.Invalidate();
        }

        private void GarantirMusicaVisivelNaGrid(int index)
        {
            if (lvTracks == null || index < 0 || index >= lvTracks.VirtualListSize)
                return;

            try
            {
                if (lvTracks.Items.Count == 0)
                    return;

                int topIndex = lvTracks.TopItem?.Index ?? 0;
                int itemHeight = lvTracks.GetItemRect(topIndex).Height;
                if (itemHeight <= 0)
                {
                    lvTracks.EnsureVisible(index);
                    return;
                }

                int linhasVisiveis = Math.Max(1, lvTracks.ClientSize.Height / itemHeight);
                int bottomIndex = Math.Min(lvTracks.VirtualListSize - 1, topIndex + linhasVisiveis - 1);

                if (index >= topIndex && index <= bottomIndex)
                    return;

                int novoTopIndex = index < topIndex
                    ? index
                    : Math.Max(0, index - linhasVisiveis + 2);

                novoTopIndex = Math.Min(novoTopIndex, Math.Max(0, lvTracks.VirtualListSize - 1));
                lvTracks.TopItem = lvTracks.Items[novoTopIndex];
            }
            catch (Exception ex)
            {
                LogService.GravarErro("GarantirMusicaVisivelNaGrid", ex);
                try { lvTracks.EnsureVisible(index); } catch { }
            }
        }

        #endregion

        #region Maximizado

        private void AtualizarTamanhoDasFontes()
        {
            bool estaMaximizado = (this.WindowState == FormWindowState.Maximized);

            float tamanhoGrid = estaMaximizado ? FONTE_MAX_GRID : FONTE_NORMAL_GRID;
            float tamanhoLateral = estaMaximizado ? FONTE_MAX_LATERAL : FONTE_NORMAL_LATERAL;

            // 1. Ajusta a Grid de MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsicas
            if (lvTracks != null)
            {
                lvTracks.Font = new Font("Segoe UI", tamanhoGrid, FontStyle.Regular);

                AjustarColunasGrid();

                // Importante: No modo virtual, ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â s vezes precisa forÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ar o refresh do layout
                lvTracks.Refresh();
            }

            // 2. Ajusta a Lista Lateral (Aqui os checks crescem)
            if (_clbPlaylistsLateral != null)
            {
                // Ao mudar a fonte aqui, o quadradinho [ ] cresce automaticamente
                _clbPlaylistsLateral.Font = new Font("Segoe UI", tamanhoLateral, FontStyle.Regular);

                // ForÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§a o redimensionamento dos itens
                _clbPlaylistsLateral.Refresh();
            }
        }

        //private void AtualizarTamanhoDasFontes()
        //{
        //    bool estaMaximizado = (this.WindowState == FormWindowState.Maximized);

        //    float tamanhoGrid = estaMaximizado ? FONTE_MAX_GRID : FONTE_NORMAL_GRID;
        //    float tamanhoLateral = estaMaximizado ? FONTE_MAX_LATERAL : FONTE_NORMAL_LATERAL;

        //    // 1. Ajusta a Grid de MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsicas
        //    if (lvTracks != null)
        //    {
        //        lvTracks.Font = new Font("Segoe UI", tamanhoGrid, FontStyle.Regular);

        //        // --- AJUSTE DINÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã…Â¡MICO DE COLUNAS ---
        //        // Pegamos a largura ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºtil total da grid (descontando uma margem para a barra de rolagem)
        //        int larguraTotal = lvTracks.ClientSize.Width - 25;

        //        if (estaMaximizado)
        //        {
        //            // No modo maximizado, damos prioridade para a MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica e Banda
        //            lvTracks.Columns[2].Width = 120; // Tempo um pouco maior para a fonte grande
        //            int resto = larguraTotal - 120;
        //            lvTracks.Columns[0].Width = (int)(resto * 0.65); // 65% para MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica
        //            lvTracks.Columns[1].Width = (int)(resto * 0.35); // 35% para Banda
        //        }
        //        else
        //        {
        //            // No modo normal (conforme configuramos antes)
        //            lvTracks.Columns[2].Width = 70;
        //            int resto = larguraTotal - 70;
        //            lvTracks.Columns[0].Width = (int)(resto * 0.60);
        //            lvTracks.Columns[1].Width = (int)(resto * 0.40);
        //        }

        //        lvTracks.Refresh();
        //    }

        //    // 2. Ajusta a Lista Lateral
        //    if (_clbPlaylistsLateral != null)
        //    {
        //        _clbPlaylistsLateral.Font = new Font("Segoe UI", tamanhoLateral, FontStyle.Regular);
        //    }
        //}

        #endregion

        #region Spectrum

        private void Spectrum_DoubleClicked(object sender, EventArgs e)
        {
            if (_visualizerWindow != null && !_visualizerWindow.IsDisposed && _visualizerWindow.Visible)
            {
                _visualizerWindow.BringToFront();
                return;
            }

            // O duplo-clique usa o mesmo ponto de entrada das visualizacoes Full.
            AbrirVisualizador(_currentVisualizerIndex);
        }

        //private void Spectrum_DoubleClicked(object sender, EventArgs e)
        //{
        //    // Evita abrir duplicado
        //    if (_visualizerWindow != null && !_visualizerWindow.IsDisposed && _visualizerWindow.Visible)
        //    {
        //        _visualizerWindow.BringToFront();
        //        return;
        //    }

        //    _emTelaCheia = true;
        //    _visualizerWindow = new XP3.Visualizers.VisualizerRadial();

        //    // --- LÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã…â€œGICA DE TELAS (VJ MODE) ---
        //    Screen[] telas = Screen.AllScreens;

        //    if (telas.Length > 1)
        //    {
        //        // 1. Manda o Visualizer para a Tela 2
        //        _visualizerWindow.PosicionarNaSegundaTela();

        //        // 2. Verifica onde o Player (Janela Principal) estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡
        //        Screen telaDoPlayer = Screen.FromControl(this);

        //        // Se o player estiver na mesma tela que o Visualizer vai abrir (Tela 2), 
        //        // ou se simplesmente quisermos forÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ar ele para a Tela 1:

        //        // Se o player NÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O estiver na tela principal (estiver na secundÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ria)
        //        if (!telaDoPlayer.Primary)
        //        {
        //            // Manda o Player para a Tela 1 (Principal)
        //            this.StartPosition = FormStartPosition.Manual;
        //            this.Location = telas[0].WorkingArea.Location;
        //        }

        //        this.FazSpectrum = false;
        //        this.WindowState = FormWindowState.Minimized;
        //    }
        //    else
        //    {
        //        // Comportamento para monitor ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºnico: Player se esconde, Visualizer domina
        //        this.WindowState = FormWindowState.Minimized;
        //        _visualizerWindow.WindowState = FormWindowState.Maximized;
        //    }

        //    // --- EVENTOS DE FECHAMENTO ---
        //    _visualizerWindow.FormClosed += (s, args) =>
        //    {
        //        _emTelaCheia = false;

        //        // Quando fechar o visualizer, o player volta ao normal na tela onde estiver
        //        if (this.WindowState == FormWindowState.Minimized)
        //        {
        //            this.WindowState = FormWindowState.Normal;
        //        }

        //        this.Show();
        //        this.Activate();
        //    };

        //    // Finalmente, exibe o visualizador
        //    _visualizerWindow.Show();
        //}

        #endregion

        private void TimerProgresso_Tick(object sender, EventArgs e)
        {
            AtualizarTextoBotaoPlay();
            if (chkToggleProg != null
                && chkToggleProg.Checked
                && (DateTime.Now - _ultimaAtualizacaoProximaProgramacao).TotalSeconds >= 30)
            {
                AtualizarStatusCue();
                AtualizarIndicadorProximaProgramacao();
            }

            if (_player == null || _player.CurrentTrack == null)
            {
                modernSeekBar1.Value = 0;
                _ultimoPercentualAppBarLogado = -1;
                if (_appBarVisualizer != null && !_appBarVisualizer.IsDisposed)
                    _appBarVisualizer.AtualizarProgresso(0);
                if (lblTempoAtual != null) lblTempoAtual.Visible = false;
                AtualizarAppBarStatus();
                return;
            }

            var trackAtual = _player.CurrentTrack;
            double duracaoReferencia = trackAtual.CutFim > 0 ? trackAtual.CutFim : _player.TotalTime.TotalSeconds;

            // --- ÃƒÅ¡NICO LUGAR QUE MEXE NO TEXTO DO LABEL ---
            if (lblTempoAtual != null)
            {
                lblTempoAtual.Visible = true;
                TimeSpan tempoTotalTS = TimeSpan.FromSeconds(duracaoReferencia);
                TimeSpan tempoAtualTS = _player.CurrentTime;

                if (_mostrarTempoRestante)
                {
                    double restante = duracaoReferencia - tempoAtualTS.TotalSeconds;
                    if (restante < 0) restante = 0;
                    lblTempoAtual.Text = $"-{TimeSpan.FromSeconds(restante):mm\\:ss} / {tempoTotalTS:mm\\:ss}";
                }
                else
                {
                    lblTempoAtual.Text = $"{tempoAtualTS:mm\\:ss} / {tempoTotalTS:mm\\:ss}";
                }
            }

            AtualizarAppBarStatus();

            // --- LÃƒâ€œGICA DE BARRA E PRÃƒâ€œXIMA MÃƒÅ¡SICA ---
            if (_player.TotalTime.TotalSeconds > 0)
            {
                double posicaoAtual = _player.CurrentTime.TotalSeconds;
                double percentualAppBar = posicaoAtual / _player.TotalTime.TotalSeconds;
                if (double.IsNaN(percentualAppBar) || double.IsInfinity(percentualAppBar))
                    percentualAppBar = 0;
                percentualAppBar = Math.Max(0.0, Math.Min(1.0, percentualAppBar));
                int valorAppBar = (int)Math.Round(percentualAppBar * 1000.0);
                int percentualInteiro = (int)Math.Round(percentualAppBar * 100.0);
                if (_ultimoPercentualAppBarLogado != percentualInteiro)
                {
                    _ultimoPercentualAppBarLogado = percentualInteiro;
                    System.Diagnostics.Debug.WriteLine("[APPBAR/PROGRESS] Current=" + posicaoAtual
                        + " Total=" + _player.TotalTime.TotalSeconds
                        + " Percent=" + percentualInteiro);
                }
                if (_appBarVisualizer != null && !_appBarVisualizer.IsDisposed)
                    _appBarVisualizer.AtualizarProgresso(valorAppBar);

                if (trackAtual.CutFim > 0 && posicaoAtual >= trackAtual.CutFim)
                {
                    _trackFinalizadaNaturalmenteId = trackAtual.Id;
                    _marcarMusicaAnteriorNaTroca = true;
                    if (_player != null)
                    {
                        bool persistiu = _player.PersistirMedicaoMaxVolPendenteSeFimNatural("AtualizarTempoFimNatural");
                        bool historico = _player.RegistrarHistoricoMusicaSeFimNatural("CutFim");
                        if (_retornoAEscolherAposScanPendente && _trackIdRetornoAEscolherAposScan == trackAtual.Id)
                        {
                            int idAEscolher = _trackRepo.GetOrCreatePlaylist("AEscolher");
                            _retornoAEscolherAposScanPendente = false;
                            _trackIdRetornoAEscolherAposScan = null;
                            _player.SolicitarTrocaDePlaylistAposFimNatural(idAEscolher);
                        }
                        Debug.WriteLine($"[PLAY/PERSIST] CutFim trackId={trackAtual.Id} historico={historico} maxVolPersistido={persistiu}");
                        Debug.WriteLine($"[PROG/MAXVOL FLOW] Antes da troca pelo tempo persistiu={persistiu} medicaoPendente={_player.TemMedicaoMaxVolPendente} trackIdMedindo={_player.TrackIdMedicaoMaxVolPendente?.ToString() ?? "null"}");
                    }
                    if (_proximaListaPendenteId > 0) TrocarListaAgendada();
                    else _player.NextAutomatico();
                    return;
                }

                double porcentagem = posicaoAtual / _player.TotalTime.TotalSeconds;
                modernSeekBar1.Value = Math.Min(porcentagem, 1.0);

                // REMOVIDO: lblTempoAtual.Text aqui (O erro estava aqui!)
            }
        }

        private ContextoReproducao ObterContextoAtivo()
        {
            return _modoEscolhaAtivo ? _contextoEscolha : _contextoProgramacao;
        }

        private ContextoReproducao ObterContextoDestino()
        {
            return _modoEscolhaAtivo ? _contextoProgramacao : _contextoEscolha;
        }

        private void SalvarContextoAtual(ContextoReproducao contexto)
        {
            if (contexto == null)
                return;

            contexto.PlaylistId = _currentPlaylistId;
            contexto.Tracks = _allTracks == null
                ? new List<Track>()
                : new List<Track>(_allTracks);
            contexto.CurrentIndex = _player == null ? -1 : _player.CurrentIndex;
            contexto.TrackId = _player?.CurrentPlaybackTrackId
                ?? _player?.CurrentTrack?.Id
                ?? -1;

            if (contexto.TrackId >= 0)
            {
                int indicePorTrackId = contexto.Tracks.FindIndex(track => track != null && track.Id == contexto.TrackId);
                if (indicePorTrackId >= 0)
                    contexto.CurrentIndex = indicePorTrackId;
            }

            contexto.Posicao = _player == null ? TimeSpan.Zero : _player.CurrentTime;
            contexto.EstavaTocando = _player != null && _player.IsPlaying;
            contexto.SelectedIndex = ObterIndiceSelecionadoDaGrid();
            contexto.TopIndex = ObterIndiceSuperiorDaGrid();
            contexto.PossuiEstado = true;

            if (contexto.Tipo == TipoContextoReproducao.Escolha)
            {
                Debug.WriteLine($"[MODO ESCOLHA][CONTEXTO] PlaylistId={contexto.PlaylistId} TrackId={contexto.TrackId} PosicaoMs={contexto.Posicao.TotalMilliseconds:0} Tocando={contexto.EstavaTocando} CurrentIndex={contexto.CurrentIndex}");
            }
        }

        private int ObterIndiceSelecionadoDaGrid()
        {
            if (lvTracks == null || lvTracks.IsDisposed || lvTracks.SelectedIndices.Count == 0)
                return -1;

            int index = lvTracks.SelectedIndices[0];
            return index >= 0 && index < (_allTracks?.Count ?? 0) ? index : -1;
        }

        private int ObterIndiceSuperiorDaGrid()
        {
            if (lvTracks == null || lvTracks.IsDisposed || lvTracks.VirtualListSize <= 0)
                return -1;

            try
            {
                return lvTracks.TopItem == null ? -1 : lvTracks.TopItem.Index;
            }
            catch
            {
                return -1;
            }
        }

        private void SalvarEstadosTransitoriosDoContexto(ContextoReproducao contexto)
        {
            if (contexto == null)
                return;

            Dictionary<int, int> marcadasParaRemover = contexto.Tipo == TipoContextoReproducao.Escolha
                ? _tracksMarcadasParaRemoverEscolha
                : _tracksMarcadasParaRemoverProgramacao;
            Dictionary<int, int> marcadasParaApagar = contexto.Tipo == TipoContextoReproducao.Escolha
                ? _tracksMarcadasParaApagarEscolha
                : _tracksMarcadasParaApagarProgramacao;

            marcadasParaRemover.Clear();
            marcadasParaApagar.Clear();
            foreach (KeyValuePair<int, int> item in _tracksMarcadasParaRemover)
                marcadasParaRemover[item.Key] = item.Value;
            foreach (KeyValuePair<int, int> item in _tracksMarcadasParaApagar)
                marcadasParaApagar[item.Key] = item.Value;

            if (contexto.Tipo == TipoContextoReproducao.Escolha)
                _proximaListaEscolhaPendenteId = _proximaListaPendenteId;
            else
                _proximaListaProgramacaoPendenteId = _proximaListaPendenteId;
        }

        private void RestaurarEstadosTransitoriosDoContexto(ContextoReproducao contexto)
        {
            Dictionary<int, int> marcadasParaRemover = contexto.Tipo == TipoContextoReproducao.Escolha
                ? _tracksMarcadasParaRemoverEscolha
                : _tracksMarcadasParaRemoverProgramacao;
            Dictionary<int, int> marcadasParaApagar = contexto.Tipo == TipoContextoReproducao.Escolha
                ? _tracksMarcadasParaApagarEscolha
                : _tracksMarcadasParaApagarProgramacao;

            _tracksMarcadasParaRemover.Clear();
            _tracksMarcadasParaApagar.Clear();
            foreach (KeyValuePair<int, int> item in marcadasParaRemover)
                _tracksMarcadasParaRemover[item.Key] = item.Value;
            foreach (KeyValuePair<int, int> item in marcadasParaApagar)
                _tracksMarcadasParaApagar[item.Key] = item.Value;

            _proximaListaPendenteId = contexto.Tipo == TipoContextoReproducao.Escolha
                ? _proximaListaEscolhaPendenteId
                : _proximaListaProgramacaoPendenteId;

            // A troca tecnica nao representa o fim de uma faixa em nenhum contexto.
            _musicaAnterior = null;
            _trackFinalizadaNaturalmenteId = null;
            _fimNaturalNaListaAEscolher = false;
            _marcarMusicaAnteriorNaTroca = false;
        }

        private bool RestaurarContexto(ContextoReproducao contexto)
        {
            if (contexto == null || !contexto.PossuiEstado)
                return false;

            _currentPlaylistId = contexto.PlaylistId;
            _listaAtualId = contexto.PlaylistId;
            _listaAtualEhBanda = false;
            _allTracks = contexto.Tracks == null
                ? new List<Track>()
                : new List<Track>(contexto.Tracks);
            RestaurarEstadosTransitoriosDoContexto(contexto);

            if (_player != null)
            {
                _player.CurrentPlaylistId = _currentPlaylistId;
                _player.SetPlaylist(_allTracks);
            }

            string nomeLista = _trackRepo.GetPlaylistName(_currentPlaylistId);
            if (lblPlaylistTitle != null)
                lblPlaylistTitle.Text = (nomeLista ?? string.Empty).ToUpper();
            if (lblTrackCount != null)
                lblTrackCount.Text = $"{_allTracks.Count} músicas encontradas";

            if (ListaAtualEhAEscolher())
                SincronizarCicloAvaliacaoComPlaylist(_allTracks);
            else
                DefinirVisibilidadeRecomendacaoAEscolher(false, "FORA_AESCOLHER");

            SelecionarPlaylistLateralPorId(_currentPlaylistId);

            ConfigurarColunasGrid();
            SincronizarVirtualListSize("RestaurarContexto");

            int indiceResolvido = -1;
            if (contexto.TrackId >= 0)
                indiceResolvido = _allTracks.FindIndex(track => track != null && track.Id == contexto.TrackId);
            else if (contexto.CurrentIndex >= 0 && contexto.CurrentIndex < _allTracks.Count)
                indiceResolvido = contexto.CurrentIndex;

            bool retomou = _player != null
                && indiceResolvido >= 0
                && indiceResolvido < _allTracks.Count
                && (contexto.TrackId >= 0
                    ? _player.ResumeContextFromTrackId(contexto.TrackId, contexto.Posicao, contexto.EstavaTocando)
                    : _player.ResumeContextFromPosition(indiceResolvido, contexto.Posicao, contexto.EstavaTocando));

            RestaurarEstadoVisualDoContexto(contexto, indiceResolvido);
            Track trackAtual = indiceResolvido >= 0 && indiceResolvido < _allTracks.Count
                ? _allTracks[indiceResolvido]
                : null;
            AtualizarInterfaceAposRestaurarContexto(trackAtual);
            _musicaAnterior = trackAtual;
            if (retomou && contexto.Tipo == TipoContextoReproducao.Escolha)
            {
                _aEscolherIniciadaNestaExecucao = true;
                Debug.WriteLine($"[AE-PRIMEIRA-ENTRADA] Evento=Retorno PrimeiraNestaExecucao=False TrackId={contexto.TrackId} PosicaoRetomadaMs={_player.CurrentTime.TotalMilliseconds:0}");
            }
            Debug.WriteLine($"[ESCOLHA-TOGGLE] RestaurarContexto PlaylistId={_currentPlaylistId} TrackId={contexto.TrackId} PosicaoMs={contexto.Posicao.TotalMilliseconds:0} Tocando={contexto.EstavaTocando} Resultado={(retomou ? "SUCESSO" : "FALHA")}");
            return retomou;
        }

        private bool ContextoPodeSerRestaurado(ContextoReproducao contexto, out string motivo)
        {
            motivo = string.Empty;
            if (contexto == null || !contexto.PossuiEstado)
            {
                motivo = "ContextoInexistente";
                return false;
            }

            if (contexto.PlaylistId <= 0)
            {
                motivo = "PlaylistIdInvalido";
                return false;
            }

            if (contexto.Tracks == null || contexto.Tracks.Count == 0)
            {
                motivo = "PlaylistSemFaixas";
                return false;
            }

            Track faixa = contexto.Tracks.FirstOrDefault(track => track != null && track.Id == contexto.TrackId);
            if (faixa == null)
            {
                motivo = "TrackIdNaoEncontrado";
                return false;
            }

            if (!_trackRepo.GetTrackIdsByPlaylist(contexto.PlaylistId).Contains(contexto.TrackId))
            {
                motivo = "TrackNaoPertenceMaisAPlaylist";
                return false;
            }

            if (string.IsNullOrWhiteSpace(faixa.FilePath) || !File.Exists(faixa.FilePath))
            {
                motivo = "ArquivoInacessivel";
                return false;
            }

            if (contexto.Posicao < TimeSpan.Zero || contexto.Posicao.TotalMilliseconds < 0)
            {
                motivo = "PosicaoInvalida";
                return false;
            }

            return true;
        }

        private void CapturarOrigemAntesDeEntrarAEscolher(int playlistDestinoId)
        {
            if (playlistDestinoId <= 0 || ListaAtualEhAEscolher())
                return;

            string nomeDestino = _trackRepo?.GetPlaylistName(playlistDestinoId);
            if (!EhPlaylistAEscolher(nomeDestino))
                return;

            int? trackIdEmExecucao = _player?.CurrentPlaybackTrackId;
            if (trackIdEmExecucao.HasValue)
            {
                SalvarContextoAtual(_contextoProgramacao);
            }
            else
            {
                _contextoProgramacao.PlaylistId = _currentPlaylistId;
                _contextoProgramacao.Tracks = _allTracks == null ? new List<Track>() : new List<Track>(_allTracks);
                _contextoProgramacao.CurrentIndex = -1;
                _contextoProgramacao.TrackId = -1;
                _contextoProgramacao.Posicao = TimeSpan.Zero;
                _contextoProgramacao.EstavaTocando = false;
                _contextoProgramacao.SelectedIndex = ObterIndiceSelecionadoDaGrid();
                _contextoProgramacao.TopIndex = ObterIndiceSuperiorDaGrid();
                _contextoProgramacao.PossuiEstado = true;
                _ultimaPlaylistNormalId = _currentPlaylistId;
            }

            if (!ListaAtualEhAEscolher() && _currentPlaylistId > 0)
            {
                _ultimaPlaylistNormalId = _currentPlaylistId;
                _iniService.Write("Player", "LastNormalPlaylistId", _currentPlaylistId.ToString());
            }

            SalvarEstadosTransitoriosDoContexto(_contextoProgramacao);
            Debug.WriteLine($"[ESCOLHA-TOGGLE] CapturaOrigem AntesEntrada PlaylistId={_contextoProgramacao.PlaylistId} TrackId={_contextoProgramacao.TrackId} PosicaoMs={_contextoProgramacao.Posicao.TotalMilliseconds:0} Tocando={_contextoProgramacao.EstavaTocando}");
        }

        private void RestaurarEstadoVisualDoContexto(ContextoReproducao contexto, int indiceDaFaixa)
        {
            if (lvTracks == null || lvTracks.IsDisposed || lvTracks.VirtualListSize <= 0)
                return;

            int indiceSelecionado = contexto.SelectedIndex;
            if (indiceSelecionado < 0 || indiceSelecionado >= lvTracks.VirtualListSize)
                indiceSelecionado = indiceDaFaixa;

            try
            {
                lvTracks.SelectedIndices.Clear();
                if (indiceSelecionado >= 0 && indiceSelecionado < lvTracks.VirtualListSize)
                    lvTracks.SelectedIndices.Add(indiceSelecionado);

                if (contexto.TopIndex >= 0 && contexto.TopIndex < lvTracks.VirtualListSize && lvTracks.Items.Count > contexto.TopIndex)
                    lvTracks.TopItem = lvTracks.Items[contexto.TopIndex];
                else if (indiceSelecionado >= 0)
                    GarantirMusicaVisivelNaGrid(indiceSelecionado);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[MODO ESCOLHA] Nao foi possivel restaurar estado visual: " + ex.Message);
                if (indiceSelecionado >= 0)
                    GarantirMusicaVisivelNaGrid(indiceSelecionado);
            }

            lvTracks.Refresh();
        }

        private void AtualizarInterfaceAposRestaurarContexto(Track track)
        {
            AtualizarTextoBotaoPlay();
            _mostrarTempoRestante = false;
            _ultimaTrocaRelogio = DateTime.MinValue;

            if (track != null)
            {
                _trackTotalSeconds = track.Duration.TotalSeconds;
                _trackCutIni = Math.Max(0, track.CutIni);
                _trackCutFim = Math.Max(0, track.CutFim);
                AtualizarCaptionJanela(track);
                AtualizarPainelLateral(track);
            }

            AtualizarStatusCue();
            AtualizarAppBarStatus();
            if (modernSeekBar1 != null)
            {
                modernSeekBar1.Visible = track != null;
                modernSeekBar1.Invalidate();
            }
        }

        private bool CarregarContextoEscolhaInicial()
        {
            Playlist playlistAEscolher = _trackRepo.GetAllPlaylists()
                .FirstOrDefault(playlist => EhPlaylistAEscolher(playlist.Name));
            if (playlistAEscolher == null)
            {
                lblStatus.Text = "Lista AESCOLHER nao encontrada.";
                lblStatus.ForeColor = Color.Orange;
                return false;
            }

            _currentPlaylistId = playlistAEscolher.Id;
            _listaAtualId = playlistAEscolher.Id;
            _listaAtualEhBanda = false;
            _allTracks = _trackRepo.GetTracksByPlaylist(playlistAEscolher.Id)
                .Where(track => track != null)
                .OrderBy(track => track.BandName ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(track => track.Title ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            _playlistIdAEscolherCiclo = playlistAEscolher.Id;
            SincronizarCicloAvaliacaoComPlaylist(_allTracks);
            RestaurarEstadosTransitoriosDoContexto(_contextoEscolha);

            if (_player != null)
            {
                _player.CurrentPlaylistId = _currentPlaylistId;
                _player.SetPlaylist(_allTracks);
            }

            if (lblPlaylistTitle != null)
                lblPlaylistTitle.Text = ObterTextoVisualPlaylist(playlistAEscolher.Name).ToUpper();
            if (lblTrackCount != null)
                lblTrackCount.Text = $"{_allTracks.Count} músicas encontradas";
            ConfigurarColunasGrid();
            SincronizarVirtualListSize("PrimeiroContextoEscolha");
            lvTracks.Refresh();

            if (_allTracks.Count == 0 || _player == null)
            {
                AtualizarInterfaceAposRestaurarContexto(null);
                Debug.WriteLine($"[AE-PRIMEIRA-ENTRADA] Evento=Falha Motivo={(_allTracks.Count == 0 ? "ListaVazia" : "PlayerIndisponivel")}");
                return true;
            }

            return IniciarPrimeiraFaixaAEscolher("BotaoEscolha");
        }

        private bool IniciarPrimeiraFaixaAEscolher(string origem)
        {
            if (_aEscolherIniciadaNestaExecucao || _player == null || _allTracks == null || _allTracks.Count == 0)
                return false;

            Track primeiraExibida = _allTracks[0];
            if (primeiraExibida == null)
            {
                Debug.WriteLine($"[AE-PRIMEIRA-ENTRADA] Evento=Falha Origem={origem} Motivo=PrimeiraFaixaNula");
                return false;
            }

            Debug.WriteLine($"[AE-PRIMEIRA-ENTRADA] Evento=Entrada PrimeiraNestaExecucao=True PlaylistOrigemId={_contextoProgramacao.PlaylistId} PlaylistAEscolherId={_currentPlaylistId} Origem={origem}");
            bool iniciou = _player.PlayFromBeginning(0);

            bool iniciouFaixaEsperada = iniciou
                && _player.CurrentPlaybackTrackId == primeiraExibida.Id
                && _player.CurrentTrack != null
                && _player.CurrentTrack.Id == primeiraExibida.Id;
            if (!iniciouFaixaEsperada)
            {
                Debug.WriteLine($"[AE-PRIMEIRA-ENTRADA] Evento=Falha Origem={origem} Motivo=FaixaInicialDivergente TrackEsperado={primeiraExibida.Id} TrackExecutado={_player.CurrentPlaybackTrackId?.ToString() ?? "null"}");
                return false;
            }

            _aEscolherIniciadaNestaExecucao = true;
            Debug.WriteLine($"[AE-PRIMEIRA-ENTRADA] Evento=Inicio Indice=0 TrackId={primeiraExibida.Id} PosicaoMs={_player.CurrentTime.TotalMilliseconds:0} Origem={origem}");
            return true;
        }

        private void EntrarModoEscolha()
        {
            if (_modoEscolhaAtivo)
                return;

            _trocaDeContextoEmAndamento = true;
            try
            {
                SalvarContextoAtual(_contextoProgramacao);
                SalvarEstadosTransitoriosDoContexto(_contextoProgramacao);

                if (_contextoEscolha.PossuiEstado)
                {
                    if (!ContextoPodeSerRestaurado(_contextoEscolha, out string motivo))
                    {
                        Debug.WriteLine($"[ESCOLHA-TOGGLE] Acao=ON Resultado=FALHA Motivo={motivo}");
                        return;
                    }
                }

                Debug.WriteLine($"[ESCOLHA-TOGGLE] Acao=ON OrigemPlaylistId={_contextoProgramacao.PlaylistId} OrigemTrackId={_contextoProgramacao.TrackId} OrigemPosicaoMs={_contextoProgramacao.Posicao.TotalMilliseconds:0}");
                _player?.SuspendContextPlayback();

                _modoEscolhaAtivo = true;
                if (_contextoEscolha.PossuiEstado)
                {
                    if (!RestaurarContexto(_contextoEscolha))
                    {
                        _modoEscolhaAtivo = false;
                        RestaurarContexto(_contextoProgramacao);
                    }
                }
                else if (!CarregarContextoEscolhaInicial())
                {
                    _modoEscolhaAtivo = false;
                    RestaurarContexto(_contextoProgramacao);
                }
            }
            finally
            {
                _trocaDeContextoEmAndamento = false;
            }
        }

        private bool SairModoEscolha()
        {
            CancelarAvisoAEscolher30s("SAIDA_AESCOLHER");
            // AEscolher tambem pode ter sido aberta pelo fluxo normal do player,
            // antes de o estado visual do modo ser sincronizado.
            if (!_modoEscolhaAtivo && !ListaAtualEhAEscolher())
                return false;

            int playlistAEscolherId = _currentPlaylistId;
            int? trackAEscolher = _player?.CurrentPlaybackTrackId;
            TimeSpan posicaoAEscolher = _player?.CurrentTime ?? TimeSpan.Zero;
            Debug.WriteLine($"[ESCOLHA-OFF] Evento=Clique PlaylistAtualId={playlistAEscolherId} TrackId={trackAEscolher?.ToString() ?? "null"} PosicaoMs={posicaoAEscolher.TotalMilliseconds:0}");

            _trocaDeContextoEmAndamento = true;
            try
            {
            SalvarContextoAtual(_contextoEscolha);
            SalvarEstadosTransitoriosDoContexto(_contextoEscolha);

            if (!TentarPrepararDestinoNormalAposEscolha(
                out int playlistDestinoId,
                out List<Track> tracksDestino,
                out bool retomarContextoExato,
                out string modoDestino,
                out string motivoDestino))
            {
                Debug.WriteLine($"[ESCOLHA-OFF] Evento=Destino OrigemValida={ContextoPodeSerRestaurado(_contextoProgramacao, out _)} ProgramacaoAtiva={_player?.ProgramacaoAtiva ?? false} DestinoPlaylistId=0 Motivo={motivoDestino}");
                lblStatus.Text = _player != null && _player.ProgramacaoAtiva
                    ? "A Programação não possui uma playlist normal tocável para este horário. AEscolher continua ativa."
                    : "Não foi possível sair de AEscolher. Escolha uma playlist normal tocável para continuar.";
                lblStatus.ForeColor = Color.Orange;
                MessageBox.Show(this, lblStatus.Text, "ESCOLHA OFF", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            bool origemValida = retomarContextoExato;
            int trackDestinoId = retomarContextoExato ? _contextoProgramacao.TrackId : -1;
            Debug.WriteLine($"[ESCOLHA-OFF] Evento=Destino OrigemValida={origemValida} ProgramacaoAtiva={_player?.ProgramacaoAtiva ?? false} DestinoPlaylistId={playlistDestinoId} Motivo={motivoDestino}");
            Debug.WriteLine($"[ESCOLHA-OFF] Evento=Transicao PlaylistDestinoId={playlistDestinoId} TrackDestinoId={(trackDestinoId >= 0 ? trackDestinoId.ToString() : "null")} Modo={(retomarContextoExato ? "RETOMADA" : modoDestino)}");
            _restauracaoInicialProtecaoAtiva = false;

                bool haviaAudio = _player?.CurrentPlaybackTrackId != null;
                bool suspendeu = _player?.SuspendContextPlayback() ?? false;
                if (haviaAudio && !suspendeu)
                {
                    Debug.WriteLine("[ESCOLHA-OFF] Evento=Falha Etapa=Suspensao Motivo=PlayerNaoConseguiuSuspender");
                    return false;
                }

                _modoEscolhaAtivo = false;
                bool restaurou = false;
                if (retomarContextoExato)
                {
                    _contextoProgramacao.Tracks = tracksDestino;
                    restaurou = RestaurarContexto(_contextoProgramacao);
                }

                if (!restaurou)
                {
                    if (retomarContextoExato)
                        Debug.WriteLine("[ESCOLHA-OFF] Evento=Falha Etapa=Retomada Motivo=FalhaAoRestaurarTrackDeOrigem; tentando reproducao normal da playlist preparada");

                    restaurou = CarregarEIniciarDestinoNormal(playlistDestinoId);
                    modoDestino = retomarContextoExato ? "FALLBACK" : modoDestino;
                }

                if (!restaurou)
                {
                    _modoEscolhaAtivo = true;
                    _player.CurrentPlaylistId = playlistAEscolherId;
                    bool rollbackOk = RestaurarContexto(_contextoEscolha);
                    Debug.WriteLine($"[ESCOLHA-OFF] Evento=Falha Etapa=Carregamento Motivo=DestinoNaoIniciou RollbackAEscolher={rollbackOk}");
                    lblStatus.Text = "A playlist normal não pôde iniciar. AEscolher foi mantida.";
                    lblStatus.ForeColor = Color.Orange;
                    return false;
                }

                _ultimaPlaylistNormalId = playlistDestinoId;
                _playlistSaidaManualAEscolherId = playlistDestinoId;
                _iniService.Write("Player", "LastPlaylistId", playlistDestinoId.ToString());
                if (!retomarContextoExato)
                    SalvarContextoAtual(_contextoProgramacao);

                Debug.WriteLine($"[ESCOLHA-OFF] Evento=Resultado Sucesso=True PlaylistAtualId={_currentPlaylistId} TrackExecutado={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} Botao=ESCOLHA ON Modo={modoDestino}");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[ESCOLHA-OFF] Evento=Falha Etapa=ExcecaoTransicao Motivo={ex.Message}");
                bool rollbackOk = false;
                try
                {
                    if (_player?.CurrentPlaybackTrackId != null)
                        _player.SuspendContextPlayback();
                    _modoEscolhaAtivo = true;
                    _player.CurrentPlaylistId = playlistAEscolherId;
                    rollbackOk = RestaurarContexto(_contextoEscolha);
                }
                catch (Exception rollbackException)
                {
                    Debug.WriteLine($"[ESCOLHA-OFF] Evento=Falha Etapa=Rollback Motivo={rollbackException.Message}");
                }

                lblStatus.Text = rollbackOk
                    ? "A saída para a playlist normal falhou. AEscolher foi restaurada."
                    : "A saída falhou e AEscolher não pôde ser retomada; verifique o player.";
                lblStatus.ForeColor = Color.Orange;
                return false;
            }
            finally
            {
                _trocaDeContextoEmAndamento = false;
            }
        }

        private bool TentarPrepararDestinoNormalAposEscolha(
            out int playlistDestinoId,
            out List<Track> tracksDestino,
            out bool retomarContextoExato,
            out string modoDestino,
            out string motivo)
        {
            playlistDestinoId = 0;
            tracksDestino = null;
            retomarContextoExato = false;
            modoDestino = "FALLBACK";
            motivo = string.Empty;

            bool contextoRestauravel = ContextoPodeSerRestaurado(_contextoProgramacao, out string motivoContexto);
            if (contextoRestauravel && EhPlaylistAEscolher(_trackRepo.GetPlaylistName(_contextoProgramacao.PlaylistId)))
            {
                contextoRestauravel = false;
                motivoContexto = "ContextoOrigemApontaParaAEscolher";
            }

            if (contextoRestauravel)
            {
                playlistDestinoId = _contextoProgramacao.PlaylistId;
                tracksDestino = _trackRepo.GetTracksByPlaylist(playlistDestinoId, _contextoProgramacao.TrackId);
                Track trackSalva = tracksDestino.FirstOrDefault(track => track != null && track.Id == _contextoProgramacao.TrackId);
                if (trackSalva != null && File.Exists(trackSalva.FilePath))
                {
                    retomarContextoExato = true;
                    modoDestino = "RETOMADA";
                    motivo = "ContextoOrigemValido";
                    return true;
                }
                motivo = "TrackDeOrigemNaoCarregada";
            }
            else
            {
                motivo = motivoContexto;
            }

            if (_player != null && _player.ProgramacaoAtiva)
            {
                int? listaProgramada = _player.ObterPlaylistProgramadaAtual();
                if (!listaProgramada.HasValue)
                {
                    motivo = "ProgramacaoSemPlaylistAtual";
                    return false;
                }

                if (!TryObterPlaylistNormalTocavel(listaProgramada.Value, out tracksDestino, out string motivoPlaylist))
                {
                    motivo = "PlaylistProgramadaInvalida:" + motivoPlaylist;
                    return false;
                }

                playlistDestinoId = listaProgramada.Value;
                modoDestino = "PROGRAMACAO";
                motivo = "ContextoOrigemIndisponivel:" + motivoContexto;
                return true;
            }

            var candidatos = new[]
            {
                _contextoProgramacao.PlaylistId,
                _ultimaPlaylistNormalId,
                _playlistOrigemAEscolherId,
                _iniService.ReadInt("Player", "LastPlaylistId", 0)
            }.Where(id => id > 0).Distinct();

            foreach (int candidato in candidatos)
            {
                if (TryObterPlaylistNormalTocavel(candidato, out tracksDestino, out _))
                {
                    playlistDestinoId = candidato;
                    modoDestino = "FALLBACK";
                    motivo = "UltimaPlaylistNormalValida";
                    return true;
                }
            }

            Playlist playlistEscolhida = EscolherPlaylistNormalParaSairAEscolha();
            if (playlistEscolhida != null
                && TryObterPlaylistNormalTocavel(playlistEscolhida.Id, out tracksDestino, out motivo))
            {
                playlistDestinoId = playlistEscolhida.Id;
                modoDestino = "FALLBACK";
                motivo = "SelecaoExplicitaDoUsuario";
                return true;
            }

            motivo = "NenhumaPlaylistNormalElegivel";
            return false;
        }

        private bool TryObterPlaylistNormalTocavel(int playlistId, out List<Track> tracks, out string motivo)
        {
            tracks = null;
            motivo = string.Empty;
            if (playlistId <= 0)
            {
                motivo = "PlaylistIdInvalido";
                return false;
            }

            string nome = _trackRepo.GetPlaylistName(playlistId);
            if (string.IsNullOrWhiteSpace(nome) || EhPlaylistAEscolher(nome))
            {
                motivo = "PlaylistInexistenteOuAEscolher";
                return false;
            }

            tracks = _trackRepo.GetTracksByPlaylist(playlistId);
            if (tracks == null || !tracks.Any(track => track != null
                && track.Duration.TotalSeconds > 0
                && !string.IsNullOrWhiteSpace(track.FilePath)
                && File.Exists(track.FilePath)))
            {
                motivo = "PlaylistSemArquivoTocavel";
                return false;
            }

            return true;
        }

        private Playlist EscolherPlaylistNormalParaSairAEscolha()
        {
            List<Playlist> playlists = _trackRepo.GetAllPlaylists()
                .Where(playlist => playlist != null && !EhPlaylistAEscolher(playlist.Name))
                .Where(playlist => TryObterPlaylistNormalTocavel(playlist.Id, out _, out _))
                .OrderBy(playlist => playlist.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (playlists.Count == 0)
                return null;

            using (var dialogo = new Form())
            using (var combo = new ComboBox())
            using (var label = new Label())
            using (var aceitar = new Button())
            using (var cancelar = new Button())
            {
                dialogo.Text = "Sair de AEscolher";
                dialogo.FormBorderStyle = FormBorderStyle.FixedDialog;
                dialogo.StartPosition = FormStartPosition.CenterParent;
                dialogo.ClientSize = new Size(360, 112);
                dialogo.MaximizeBox = false;
                dialogo.MinimizeBox = false;
                dialogo.ShowInTaskbar = false;
                label.AutoSize = true;
                label.Location = new Point(12, 15);
                label.Text = "Escolha uma playlist normal:";
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.Location = new Point(12, 38);
                combo.Size = new Size(336, 21);
                combo.DataSource = playlists;
                combo.DisplayMember = "Name";
                combo.SelectedIndex = -1;
                aceitar.Text = "Abrir";
                aceitar.Enabled = false;
                combo.SelectedIndexChanged += (sender, args) => aceitar.Enabled = combo.SelectedIndex >= 0;
                aceitar.Click += (sender, args) =>
                {
                    if (combo.SelectedIndex >= 0)
                        dialogo.DialogResult = DialogResult.OK;
                };
                aceitar.Location = new Point(192, 76);
                aceitar.Size = new Size(75, 26);
                cancelar.Text = "Cancelar";
                cancelar.DialogResult = DialogResult.Cancel;
                cancelar.Location = new Point(273, 76);
                cancelar.Size = new Size(75, 26);
                dialogo.Controls.Add(label);
                dialogo.Controls.Add(combo);
                dialogo.Controls.Add(aceitar);
                dialogo.Controls.Add(cancelar);
                dialogo.AcceptButton = aceitar;
                dialogo.CancelButton = cancelar;
                return dialogo.ShowDialog(this) == DialogResult.OK ? combo.SelectedItem as Playlist : null;
            }
        }

        private bool CarregarEIniciarDestinoNormal(int playlistId)
        {
            if (!TryObterPlaylistNormalTocavel(playlistId, out _, out string motivo))
            {
                Debug.WriteLine($"[ESCOLHA-OFF] Evento=Falha Etapa=ValidacaoDestino Motivo={motivo}");
                return false;
            }

            if (!_restauracaoInicialJaTentada)
                _restauracaoInicialJaTentada = true;

            LoadPlaylist(playlistId);
            SelecionarPlaylistLateralPorId(playlistId);
            if (_currentPlaylistId != playlistId || _allTracks == null || _allTracks.Count == 0 || _player == null)
                return false;

            _player.PlayAutomatico(0);
            return _player.CurrentPlaybackTrackId.HasValue
                && _allTracks.Any(track => track != null && track.Id == _player.CurrentPlaybackTrackId.Value);
        }

        #region Grid

        private void TrocarListaAgendada()
        {
            try
            {
                int idNovaLista = _proximaListaPendenteId;
                InvalidarNavegacaoBidirecionalAEscolher("TrocarListaAgendada");
                Debug.WriteLine($"[PROG/MAXVOL FLOW] Antes LoadPlaylist lista={idNovaLista} currentPlaylist={_currentPlaylistId} currentTrackId={_player?.CurrentTrack?.Id.ToString() ?? "null"} medicaoPendente={_player?.TemMedicaoMaxVolPendente} trackIdMedindo={_player?.TrackIdMedicaoMaxVolPendente?.ToString() ?? "null"}");
                if (_player != null) _player.PersistirMedicaoMaxVolPendenteSeFimNatural("TrocarListaAgendada");
                LogService.GravarInfo("TrocaAgendada", $"Iniciando processo. Destino: {idNovaLista}");

                _proximaListaPendenteId = 0; // Zera a pendÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncia

                // 1. Carregamento
                _currentPlaylistId = idNovaLista;
                LoadPlaylist(idNovaLista);

                LogService.GravarInfo("TrocaAgendada", $"LoadPlaylist concluído para ID: {idNovaLista}. Total de músicas carregadas: {lvTracks.VirtualListSize}");

                // 2. Play
                if (lvTracks.VirtualListSize > 0)
                {
                    LogService.GravarInfo("TrocaAgendada", "Dando play na primeira música da nova lista.");
                    _player.PlayAutomatico(0);
                }
                else
                {
                    LogService.GravarInfo("TrocaAgendada", "AVISO: A nova lista está vazia!");
                }
            }
            catch (Exception ex)
            {
                LogService.GravarErro("TrocarListaAgendada", ex);
            }
        }

        private void LoadPlaylist(int? id = null, bool sincronizarPlayer = true, int? trackIdParaRetomada = null, bool incluirDuracaoDesconhecida = false)
        {
            try
            {
                bool saiuDeListaTemporariaPais = _listaTemporariaPaisAtiva;
                EncerrarListaTemporariaPais("TROCA_CONTEXTO");
                int versaoAtual = ++_versaoCargaGrid;
                bool eraCarregamentoInicial = !_restauracaoInicialJaTentada;

                // 1. DecisÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o de qual ID carregar
                // Se 'id' tiver valor, usamos ele. Se for nulo, buscamos a ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºltima do INI.
                if (id.HasValue)
                {
                    _currentPlaylistId = id.Value;
                }
                else
                {
                    _currentPlaylistId = _iniService.ReadInt("Player", "LastPlaylistId", 1);
                }

                LogService.GravarInfo("Database", $"Executando LoadPlaylist para ID: {_currentPlaylistId}");

                _listaAtualId = _currentPlaylistId;

                // --- SincronizaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o com o player ---
                if (_player != null && (sincronizarPlayer || saiuDeListaTemporariaPais))
                {
                    _player.CurrentPlaylistId = _currentPlaylistId;
                }

                string nomeLista = _trackRepo.GetPlaylistName(_currentPlaylistId);

                if (lblPlaylistTitle != null)
                    lblPlaylistTitle.Text = nomeLista.ToUpper();

                // 2. Busca os dados do banco para a lista definida
                var tracksDoBanco = _trackRepo.GetTracksByPlaylist(_currentPlaylistId, trackIdParaRetomada);

                // --- CHECAGEM DE DUPLICATAS ---
                bool duplicataDetectada = false;
                if (tracksDoBanco != null && tracksDoBanco.Count > 1)
                {
                    for (int i = 1; i < tracksDoBanco.Count; i++)
                    {
                        if (tracksDoBanco[i].FilePath == tracksDoBanco[i - 1].FilePath)
                        {
                            duplicataDetectada = true;
                            break;
                        }
                    }
                }

                if (duplicataDetectada)
                {
                    var result = MessageBox.Show(
                        "Foram detectadas músicas duplicadas nesta lista.\n\nDeseja executar o procedimento de limpeza agora?",
                        "Confirmação de Limpeza",
                        MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question);

                    if (result == DialogResult.Yes)
                    {
                        _trackRepo.LimparDuplicatasNoBanco();

                        // Chamada recursiva passando o ID atual para nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o perder a referÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncia
                        LoadPlaylist(_currentPlaylistId, true, trackIdParaRetomada, incluirDuracaoDesconhecida);

                        if (eraCarregamentoInicial && IgnorarAutoPlayInicial("LimpezaDuplicatas"))
                        {
                            return;
                        }
                        else if (_allTracks.Count > 0 && _player != null)
                        {
                            Debug.WriteLine($"[RESUME DEBUG] Chamando Play origem=LimpezaDuplicatas index=0 trackId={_allTracks[0].Id}");
                            _player.PlayAutomatico(0);
                        }
                        return;
                    }
                }

                // 3. Processamento e OrdenaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o
                bool ehAEscolherAtual = EhPlaylistAEscolher(nomeLista);
                _allTracks = tracksDoBanco?
                    .Where(t => t != null && (ehAEscolherAtual || incluirDuracaoDesconhecida || t.Duration.TotalSeconds > 0))
                    .ToList() ?? new List<Track>();
                _listaAtualEhBanda = false;

                if (ehAEscolherAtual)
                {
                    _playlistIdAEscolherCiclo = _currentPlaylistId;
                    SincronizarCicloAvaliacaoComPlaylist(_allTracks);
                }
                else
                {
                    DefinirVisibilidadeRecomendacaoAEscolher(false, "FORA_AESCOLHER");
                }

                if (!EhPlaylistAEscolher(nomeLista) && _allTracks.Count > 0)
                {
                    _ultimaPlaylistNormalId = _currentPlaylistId;
                    _iniService.Write("Player", "LastNormalPlaylistId", _currentPlaylistId.ToString());
                }

                if (!string.Equals(nomeLista?.Trim(), "AESCOLHER", StringComparison.OrdinalIgnoreCase))
                {
                    AplicarFatorOrdenacaoPorHistoricoSemanal(_allTracks, _currentPlaylistId);
                }

                Debug.WriteLine($"[GRID STATE][Playlist] total={_allTracks.Count} cinza={_allTracks.Count(t => DeveMostrarCinzaPorPular(t))}");
                _tracksComPularAlteradoNaSessao.Clear();

                if (_player != null && sincronizarPlayer)
                {
                    _player.AplicarRegraPularPulado = true;
                    Debug.WriteLine($"[PULAR] LoadPlaylist lista={_currentPlaylistId} AplicarRegraPularPulado={_player.AplicarRegraPularPulado}");
                    _player.SetPlaylist(_allTracks);
                }

                // 4. Interface
                if (lvTracks != null)
                {
                    ConfigurarColunasGrid();
                    SincronizarVirtualListSize("LoadPlaylist inicial");
                    PosicionarGridNoTopoAposLoadPlaylist("LoadPlaylist", versaoAtual);
                }
                this.CarregandoListas = true;
                RestaurarUltimaMusicaComPosicao();
                this.CarregandoListas = false;
                SincronizarVirtualListSize("LoadPlaylist final lista=" + _currentPlaylistId);
                if (lvTracks != null)
                    lvTracks.Invalidate();
                Debug.WriteLine($"[RESUME DEBUG] LoadPlaylist finalizado lista={_currentPlaylistId} RestauracaoAplicada={_restauracaoInicialAplicada}");

                if (lblTrackCount != null)
                    lblTrackCount.Text = $"{_allTracks.Count} músicas encontradas";

                AtualizarIndicadorProximaProgramacao();
                AtualizarVisibilidadeModoEscolha();
            }
            catch (Exception ex)
            {
                LogService.GravarErro("LoadPlaylist", ex);
                MessageBox.Show("Erro ao carregar lista: " + ex.Message);
            }
        }

        private void AplicarFatorOrdenacaoPorHistoricoSemanal(List<Track> tracks, int playlistId)
        {
            if (tracks == null || tracks.Count == 0 || playlistId <= 0) return;

            var ordemAnterior = tracks
                .Select((track, index) => new { Track = track, Index = index })
                .ToList();
            var contagens = _trackRepo.ObterContagemReproducoesIniciadasUltimos7Dias(
                ordemAnterior.Select(item => item.Track.Id), DateTime.Now);
            int total = ordemAnterior.Count;

            Debug.WriteLine($"[HIST/FAT] playlist={playlistId} total={total} comReproducoes7d={contagens.Count} semReproducoes7d={Math.Max(0, total - contagens.Count)}");
            foreach (var item in ordemAnterior)
            {
                int execucoes = contagens.TryGetValue(item.Track.Id, out int quantidade) ? quantidade : 0;
                double fatorPosicao = total <= 1
                    ? 1.0
                    : 1.0 - (item.Index / (double)(total - 1));
                double fatorSemana = 1.0 - (Math.Min(execucoes, 7) / 7.0);

                fatorPosicao = Math.Max(0.0, Math.Min(1.0, fatorPosicao));
                fatorSemana = Math.Max(0.0, Math.Min(1.0, fatorSemana));

                item.Track.ExecucoesUltimos7Dias = execucoes;
                item.Track.FatorPosicaoLista = fatorPosicao;
                item.Track.FatorExecucoesSemana = fatorSemana;
                item.Track.FatorOrdenacaoFinal = fatorPosicao * fatorSemana;
            }

            var ordenadas = ordemAnterior
                .OrderByDescending(item => item.Track.FatorOrdenacaoFinal)
                .ThenBy(item => item.Index)
                .Select(item => item.Track)
                .ToList();

            tracks.Clear();
            tracks.AddRange(ordenadas);
            Debug.WriteLine($"[FATOR] Ordenacao aplicada playlist={playlistId} total={total}");
            Debug.WriteLine($"[FATOR] Ordenacao aplicada playlist={playlistId} total={total}");
        }
        private void SincronizarVirtualListSize(string origem)
        {
            if (lvTracks == null || lvTracks.IsDisposed)
                return;

            int count = _allTracks == null ? 0 : _allTracks.Count;
            try
            {
                int antes = lvTracks.VirtualListSize;
                if (antes != count && !_virtualSizeDivergenciaLogada)
                {
                    _virtualSizeDivergenciaLogada = true;
                    Debug.WriteLine($"[GRID/SYNC] divergencia origem={origem} antesVirtual={antes} allTracks={count}");
                }

                lvTracks.BeginUpdate();
                try
                {
                    lvTracks.SelectedIndices.Clear();
                    if (lvTracks.VirtualListSize != count)
                        lvTracks.VirtualListSize = count;
                }
                finally
                {
                    lvTracks.EndUpdate();
                }

                if (lvTracks.VirtualListSize == count)
                    _virtualSizeDivergenciaLogada = false;
                else
                    Debug.WriteLine($"[GRID/SYNC] ERRO origem={origem} virtual={lvTracks.VirtualListSize} allTracks={count}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[GRID/SYNC] ERRO origem={origem}: {ex}");
            }
        }
        private void PosicionarGridNoTopoAposLoadPlaylist(string origem, int versao)
        {
            if (lvTracks == null || lvTracks.IsDisposed || !IsHandleCreated)
                return;

            BeginInvoke(new Action(() =>
            {
                if (versao != _versaoCargaGrid)
                {
                    Debug.WriteLine($"[GRID] Topo ignorado versao antiga origem={origem}");
                    return;
                }

                try
                {
                    SincronizarVirtualListSize("AntesTopo " + origem);
                    if (lvTracks.VirtualListSize <= 0 || _allTracks == null || _allTracks.Count == 0)
                        return;

                    if (lvTracks.Items.Count > 0)
                    {
                        lvTracks.TopItem = lvTracks.Items[0];
                        Debug.WriteLine("[GRID] Topo aplicado");
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[GRID] Falha TopItem: " + ex.Message);
                }
                finally
                {
                    _bloquearScrollParaMusicaRestauradaNaAbertura = false;
                }
            }));
        }
        private void RestaurarUltimaMusica()
        {
            try
            {
                // 1. LÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âª o ID salvo no arquivo INI (SeÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o: Playback, Chave: LastTrackId)
                string strLastId = _iniService.Read("Playback", "LastTrackId");

                if (int.TryParse(strLastId, out int lastId) && lastId > 0)
                {
                    // 2. Procura em qual posiÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o da lista carregada essa mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡
                    int indexEncontrado = _allTracks.FindIndex(t => t.Id == lastId);

                    if (indexEncontrado >= 0)
                    {
                        var track = _allTracks[indexEncontrado];

                        // 3. SeleÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o Visual na Grid
                        if (lvTracks != null)
                        {
                            lvTracks.SelectedIndices.Clear();
                            lvTracks.SelectedIndices.Add(indexEncontrado);
                            GarantirMusicaVisivelNaGrid(indexEncontrado); // Faz o scroll automÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡tico atÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica
                        }

                        // 4. Carrega a mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica no Player (Inicia parado ou tocando conforme sua preferÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncia)
                        // Nota: O Play dispara o evento TrackChanged, que jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ atualiza labels e spectrum
                        if (_player != null)
                        {
                            _player.PlayAutomatico(indexEncontrado);
                        }

                        AtualizarPainelLateral(track);
                    }
                }
            }
            catch (Exception ex)
            {
                // Apenas registra o erro no log para nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o travar a abertura do programa
                System.Diagnostics.Debug.WriteLine("Erro ao restaurar última música: " + ex.Message);
            }
        }

        private void RestaurarUltimaMusicaComPosicao()
        {
            if (_restauracaoInicialJaTentada)
            {
                return;
            }

            try
            {
                int listaSalva = _iniService.ReadInt("UltimaReproducao", "ListaId", 0);
                int musicaSalva = _iniService.ReadInt("UltimaReproducao", "MusicaId", 0);
                long posicaoMs;
                long.TryParse(_iniService.Read("UltimaReproducao", "PosicaoMs", "0"), out posicaoMs);
                bool estavaTocando = string.Equals(_iniService.Read("UltimaReproducao", "EstavaTocando", "false"), "true", StringComparison.OrdinalIgnoreCase);

                if (listaSalva <= 0 || musicaSalva <= 0)
                {
                    _restauracaoInicialJaTentada = true;
                    return;
                }

                Debug.WriteLine($"[RESUME] Lido lista={listaSalva} musica={musicaSalva} posMs={posicaoMs} estavaTocando={estavaTocando}");
                Debug.WriteLine($"[RESUME] Lista atual={_currentPlaylistId}");

                if (_listaAtualEhBanda)
                {
                    _restauracaoInicialJaTentada = true;
                    Debug.WriteLine("[RESUME] Ignorado motivo=ListaBanda");
                    return;
                }

                if (listaSalva != _currentPlaylistId)
                {
                    Debug.WriteLine($"[RESUME] Ignorado motivo=ListaDiferente salva={listaSalva} atual={_currentPlaylistId}");
                    return;
                }
                int indexEncontrado = _allTracks.FindIndex(t => t != null && t.Id == musicaSalva);
                if (indexEncontrado < 0)
                {
                    Debug.WriteLine("[RESUME] Ignorado motivo=MusicaNaoEncontrada");
                    return;
                }

                Debug.WriteLine($"[RESUME] Musica restaurada encontrada index={indexEncontrado} trackId={musicaSalva}");

                if (posicaoMs < 0)
                {
                    Debug.WriteLine("[RESUME] Ignorado motivo=PosicaoInvalida");
                    posicaoMs = 0;
                }

                Track track = _allTracks[indexEncontrado];
                TimeSpan posicao = TimeSpan.FromMilliseconds(posicaoMs);
                if (track.Duration.TotalSeconds > 0d && posicao.TotalSeconds >= track.Duration.TotalSeconds)
                {
                    Debug.WriteLine("[RESUME] Ignorado motivo=PosicaoInvalida");
                    posicao = TimeSpan.Zero;
                }

                int indexParaTocar = indexEncontrado;
                _bloquearScrollParaMusicaRestauradaNaAbertura = true;
                bool iniciarTocando = true;
                Debug.WriteLine($"[RESUME] Restaurando sem rolar grid index={indexParaTocar} trackId={musicaSalva} iniciarTocando={iniciarTocando}");
                Debug.WriteLine($"[RESUME] Chamando PlayFromPosition index={indexParaTocar} trackId={track.Id} posMs={posicao.TotalMilliseconds:0} iniciarTocando={iniciarTocando}");
                LogService.GravarEventoDiagnostico($"[STARTUP-AUTOPLAY] Evento=Tentativa PlaylistId={listaSalva} TrackId={musicaSalva} Indice={indexParaTocar} Modo=RETOMADA EstadoSalvo={(estavaTocando ? "PLAYING" : "PAUSED")} PosicaoMs={posicao.TotalMilliseconds:0}");
                _restauracaoInicialEmAndamento = true;
                bool restauracaoIniciada = _player != null
                    && _player.ResumeContextFromTrackId(musicaSalva, posicao, iniciarTocando);
                if (!restauracaoIniciada)
                {
                    _restauracaoInicialEmAndamento = false;
                    Debug.WriteLine($"[RESTORE-STARTUP] Evento=Falha Motivo=ResumeContextFromTrackId ListaId={listaSalva} TrackId={musicaSalva}");
                    return;
                }
                _restauracaoInicialJaTentada = true;
                _restauracaoInicialAplicada = true;
                _restauracaoInicialProtecaoAtiva = true;
                _ignorarAutoScrollMusicaAtualNaPrimeiraAtivacao = true;
                _restauracaoInicialEmAndamento = false;
                if (EhPlaylistAEscolher(_trackRepo.GetPlaylistName(_currentPlaylistId)))
                {
                    _aEscolherIniciadaNestaExecucao = true;
                    SalvarContextoAtual(_contextoEscolha);
                    Debug.WriteLine($"[AE-PRIMEIRA-ENTRADA] Evento=Retorno PrimeiraNestaExecucao=False TrackId={musicaSalva} PosicaoRetomadaMs={_player.CurrentTime.TotalMilliseconds:0} Origem=RestauracaoInicial");
                }
                PosicionarGridNoTopoComMusicaRestaurada(_versaoCargaGrid);
                AtualizarTextoBotaoPlay();
                string estadoRestaurado = _player.IsPlaying
                    ? "PLAYING"
                    : (_player.IsPaused ? "PAUSED" : "STOPPED");
                Debug.WriteLine($"[RESTORE-STARTUP] Evento=Resultado TrackSolicitado={musicaSalva} TrackExecutado={_player.CurrentPlaybackTrackId?.ToString() ?? "null"} IndiceEncontrado={indexParaTocar} PosicaoAplicadaMs={_player.CurrentTime.TotalMilliseconds:0} Estado={estadoRestaurado}");
                Debug.WriteLine("[RESUME DEBUG] RestauracaoAplicada=True");
                AtualizarPainelLateral(track);
            }
            catch (Exception ex)
            {
                _restauracaoInicialEmAndamento = false;
                Debug.WriteLine("[RESTORE-STARTUP] Evento=Falha Motivo=ExcecaoRestauracao Mensagem=" + ex.Message);
            }
        }

        private void PosicionarGridNoTopoComMusicaRestaurada(int versao)
        {
            if (lvTracks == null || lvTracks.IsDisposed || !IsHandleCreated) return;

            BeginInvoke(new Action(() =>
            {
                if (versao != _versaoCargaGrid)
                {
                    Debug.WriteLine("[GRID] Topo restauracao ignorado versao antiga");
                    return;
                }

                try
                {
                    SincronizarVirtualListSize("RestauracaoInicial");
                    if (lvTracks.VirtualListSize > 0 && lvTracks.Items.Count > 0)
                    {
                        lvTracks.TopItem = lvTracks.Items[0];
                        Debug.WriteLine("[RESUME] Grid posicionada no topo com musica restaurada");
                    }
                }
                catch (Exception ex)
                {
                    Debug.WriteLine("[RESUME] Falha ao posicionar grid no topo: " + ex.Message);
                }
            }));
        }
        private bool IgnorarAutoPlayInicial(string origem)
        {
            if (!_restauracaoInicialProtecaoAtiva && !_restauracaoInicialEmAndamento)
            {
                return false;
            }

            Debug.WriteLine($"[RESUME DEBUG] AutoPlay inicial ignorado origem={origem} RestauracaoAplicada={_restauracaoInicialAplicada}");

            // A protecao vale apenas para o autoplay pendente do carregamento inicial.
            // Trocas posteriores de lista continuam normais.
            if (!_restauracaoInicialEmAndamento)
            {
                _restauracaoInicialProtecaoAtiva = false;
            }

            return true;
        }

        private void SalvarUltimaReproducao()
        {
            if (_contextoFechamentoCapturado)
            {
                LogService.GravarEventoDiagnostico("[AE-RESTORE-STARTUP] Evento=ContextoSobrescrito Origem=Fechamento Motivo=CapturaJaRealizada;Ignorada=True");
                return;
            }

            try
            {
                _contextoFechamentoCapturado = true;
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=FechamentoInicio PlaylistAtualId={_currentPlaylistId} TrackId={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} PosicaoMs={(_player == null ? 0 : (long)_player.CurrentTime.TotalMilliseconds)} PlayerState={(_player?.IsPlaying == true ? "PLAYING" : (_player?.IsPaused == true ? "PAUSED" : "STOPPED"))}");
                _iniService.Write("UltimaReproducao", "AEscolherFechamentoValido", "false");
                bool programacaoAtivaFechamento = _player != null && _player.ProgramacaoAtiva;
                int programacaoPlaylistFechamento = 0;
                if (programacaoAtivaFechamento)
                {
                    try
                    {
                        programacaoPlaylistFechamento = _player.ObterPlaylistProgramadaAtual() ?? 0;
                    }
                    catch (Exception exProgramacao)
                    {
                        LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=Falha Etapa=CapturarProgramacao Motivo={exProgramacao.GetType().Name}:{exProgramacao.Message}");
                    }
                }
                _iniService.Write("UltimaReproducao", "ProgramacaoAtivaFechamento", programacaoAtivaFechamento.ToString());
                _iniService.Write("UltimaReproducao", "ProgramacaoPlaylistFechamento", programacaoPlaylistFechamento.ToString());
                int playlistNormalOrigem = _iniService.ReadInt("Player", "LastNormalPlaylistId", 0);
                _iniService.Write("UltimaReproducao", "PlaylistNormalOrigem", playlistNormalOrigem.ToString());

                if (_listaAtualEhBanda || _player == null || _currentPlaylistId <= 0)
                {
                    return;
                }

                int? musicaIdEmExecucao = _player.CurrentPlaybackTrackId;
                if (!musicaIdEmExecucao.HasValue && (_player.IsPlaying || _player.IsPaused) && _player.CurrentTrack != null)
                    musicaIdEmExecucao = _player.CurrentTrack.Id;

                if (!musicaIdEmExecucao.HasValue || musicaIdEmExecucao.Value <= 0)
                {
                    Debug.WriteLine("[RESTORE-STARTUP] Evento=Falha Motivo=SemExecucaoFisicaNoFechamento");
                    return;
                }

                int musicaIdAtual = musicaIdEmExecucao.Value;

                TimeSpan posicao = _player.CurrentTime;
                if (posicao < TimeSpan.Zero || double.IsNaN(posicao.TotalMilliseconds) || double.IsInfinity(posicao.TotalMilliseconds))
                {
                    return;
                }

                bool estavaTocando = _player.IsPlaying;
                string estadoPlayer = estavaTocando ? "PLAYING" : (_player.IsPaused ? "PAUSED" : "STOPPED");
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=FechamentoInicio PlaylistAtualId={_currentPlaylistId} PlayerPlaylistId={_player.CurrentPlaylistId} TrackId={musicaIdAtual} PosicaoMs={(long)posicao.TotalMilliseconds} PlayerState={estadoPlayer}");
                _iniService.Write("UltimaReproducao", "ListaId", _currentPlaylistId.ToString());
                _iniService.Write("UltimaReproducao", "MusicaId", musicaIdAtual.ToString());
                _iniService.Write("UltimaReproducao", "PosicaoMs", ((long)posicao.TotalMilliseconds).ToString());
                _iniService.Write("UltimaReproducao", "EstavaTocando", estavaTocando.ToString());
                bool fechandoDuranteAEscolher = !_listaAtualEhBanda
                    && estavaTocando
                    && _player.CurrentPlaylistId == _currentPlaylistId
                    && EhPlaylistAEscolher(_trackRepo?.GetPlaylistName(_currentPlaylistId))
                    && _player.CurrentPlaybackTrackId == musicaIdAtual
                    && _allTracks != null
                    && _allTracks.Any(track => track != null && track.Id == musicaIdAtual);
                _iniService.Write("UltimaReproducao", "AEscolherFechamentoValido", fechandoDuranteAEscolher.ToString());
                bool persistido = ContextoReproducaoPersistidoCorresponde(
                    _currentPlaylistId, musicaIdAtual, (long)posicao.TotalMilliseconds,
                    estavaTocando, fechandoDuranteAEscolher, programacaoAtivaFechamento,
                    programacaoPlaylistFechamento);
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=ContextoPersistido PlaylistId={_currentPlaylistId} TrackId={musicaIdAtual} PosicaoMs={(long)posicao.TotalMilliseconds} EstavaTocando={estavaTocando} Resultado={(persistido ? "SUCESSO" : "FALHA")} AEscolherValida={fechandoDuranteAEscolher}");
                if (fechandoDuranteAEscolher && persistido)
                    LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=SalvarContexto PlaylistId={_currentPlaylistId} TrackId={musicaIdAtual} PosicaoMs={(long)posicao.TotalMilliseconds} ProgramacaoNoFechamento={programacaoPlaylistFechamento} ProgramacaoAtiva={programacaoAtivaFechamento} PlaylistNormalOrigem={playlistNormalOrigem}");
                Debug.WriteLine($"[RESTORE-STARTUP] Evento=Salvar ListaId={_currentPlaylistId} TrackId={musicaIdAtual} PosicaoMs={posicao.TotalMilliseconds:0} EstavaTocando={estavaTocando} CurrentTrackId={_player.CurrentTrack?.Id.ToString() ?? "null"} PlaybackTrackId={_player.CurrentPlaybackTrackId?.ToString() ?? "null"}");
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico($"[AE-RESTORE-STARTUP] Evento=ContextoPersistido Resultado=FALHA Motivo={ex.GetType().Name}:{ex.Message}");
            }
        }

        private bool ContextoReproducaoPersistidoCorresponde(int playlistId, int trackId, long posicaoMs,
            bool estavaTocando, bool aEscolherValida, bool programacaoAtiva, int programacaoPlaylistId)
        {
            return _iniService.ReadInt("UltimaReproducao", "ListaId", 0) == playlistId
                && _iniService.ReadInt("UltimaReproducao", "MusicaId", 0) == trackId
                && long.TryParse(_iniService.Read("UltimaReproducao", "PosicaoMs", "-1"), out long posicaoLida)
                && posicaoLida == posicaoMs
                && string.Equals(_iniService.Read("UltimaReproducao", "EstavaTocando", "false"), estavaTocando.ToString(), StringComparison.OrdinalIgnoreCase)
                && string.Equals(_iniService.Read("UltimaReproducao", "AEscolherFechamentoValido", "false"), aEscolherValida.ToString(), StringComparison.OrdinalIgnoreCase)
                && string.Equals(_iniService.Read("UltimaReproducao", "ProgramacaoAtivaFechamento", "false"), programacaoAtiva.ToString(), StringComparison.OrdinalIgnoreCase)
                && _iniService.ReadInt("UltimaReproducao", "ProgramacaoPlaylistFechamento", -1) == programacaoPlaylistId;
        }

        private void ConfigurarColunasGrid()
        {
            lvTracks.Columns.Clear();
            lvTracks.Scrollable = true;

            lvTracks.Columns.Add(" ", 24, HorizontalAlignment.Center);
            lvTracks.Columns.Add("Música", 350);
            lvTracks.Columns.Add("Banda", 196);
            lvTracks.Columns.Add("Tempo", 70, HorizontalAlignment.Right);
            lvTracks.Columns.Add("T", 45, HorizontalAlignment.Center);
            lvTracks.Columns.Add("P", 22, HorizontalAlignment.Center);
            lvTracks.Columns.Add("L", 22, HorizontalAlignment.Center);
            lvTracks.Columns.Add("Ultima vez", 135, HorizontalAlignment.Left);
            lvTracks.Columns.Add("País", 110, HorizontalAlignment.Left);
            lvTracks.Columns.Add("MaxVol", 70, HorizontalAlignment.Right);
            lvTracks.Columns.Add("FatLista", 70, HorizontalAlignment.Right);
            lvTracks.Columns.Add("FatSemana", 70, HorizontalAlignment.Right);
            lvTracks.Columns.Add("FatFinal", 70, HorizontalAlignment.Right);

            AjustarColunasGrid();
        }

        private void AjustarColunasGrid()
        {
            // ProteÃƒÂ§ÃƒÂ£o bÃƒÂ¡sica para garantir que a grid e as 9 colunas existem
            if (lvTracks == null || lvTracks.Columns.Count < 13) return;

            // --- AJUSTE MANUAL DE LARGURA DAS COLUNAS (EM PIXELS) ---
            // VÃƒÂ¡ alterando os valores numÃƒÂ©ricos abaixo atÃƒÂ© chegar no visual ideal.

            lvTracks.Columns[0].Width = 24;  // Coluna 0: ÃƒÂ­cone futuro
            lvTracks.Columns[1].Width = 340; // Coluna 1: MÃƒÂºsica
            lvTracks.Columns[2].Width = 196; // Coluna 2: Banda (220 - 24)
            lvTracks.Columns[3].Width = 55;  // Coluna 3: Tempo
            lvTracks.Columns[4].Width = 30;  // Coluna 4: T
            lvTracks.Columns[5].Width = 25;  // Coluna 5: P
            lvTracks.Columns[6].Width = 25;  // Coluna 6: L
            lvTracks.Columns[7].Width = 135; // Coluna 7: ÃƒÅ¡ltima Vez
            lvTracks.Columns[8].Width = 110; // Coluna 8: PaÃƒÂ­s
            lvTracks.Columns[9].Width = 70;  // Coluna 9: MaxVol
            lvTracks.Columns[10].Width = 70; // Coluna 10: FatLista
            lvTracks.Columns[11].Width = 70; // Coluna 11: FatSemana
            lvTracks.Columns[12].Width = 70; // Coluna 12: FatFinal

        }

        #endregion

        #region BotÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âµes de aÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o
        private void BtnApagarErro_Click(object sender, EventArgs e)
        {
            if (!_processandoSimAvisoAEscolher30s)
                CancelarAvisoAEscolher30s("APAGAR");
            if (_trackComErroAtual == null) return;

            Track trackApagada = _trackComErroAtual;
            int quantidadeAntes = _allTracks?.Count ?? 0;
            bool eraAEscolher = ListaAtualEhAEscolher();
            bool eraFaixaAtual = _player?.CurrentPlaybackTrackId == trackApagada.Id;
            int indiceRemovido = _allTracks?.FindIndex(track => track != null && track.Id == trackApagada.Id) ?? -1;
            Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Clique PlaylistAtualId={_currentPlaylistId} TrackId={trackApagada.Id} EraFaixaAtual={eraFaixaAtual} QuantidadeAntes={quantidadeAntes}");

            bool apagouFisicamente = false;

            // 1. Tenta apagar do DISCO
            try
            {
                if (File.Exists(trackApagada.FilePath))
                {
                    File.Delete(trackApagada.FilePath);
                    apagouFisicamente = true;
                }
            }
            catch
            {
                apagouFisicamente = false;
            }

            // 2. Apaga do BANCO DE DADOS (Listas e Tracks)
            // Mesmo se nÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o der pra apagar o arquivo (ex: bloqueado), removemos da lista visual
            try
            {
                _trackRepo.RemoverMusicaDefinitivamente(trackApagada.Id);
                if (eraFaixaAtual)
                    _player?.PararPorRemocaoManual("BtnApagarErro");
                if (eraAEscolher)
                    RegistrarDecisaoAvaliacaoAEscolher(trackApagada.Id, false, "APAGAR");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Falha Etapa=Persistencia Motivo={ex.Message}");
                lblStatus.Text = "Não foi possível remover a música da biblioteca: " + ex.Message;
                lblStatus.ForeColor = Color.Orange;
                _trackComErroAtual = null;
                btnApagarErro.Visible = false;
                return;
            }

            // 3. Remove da MEMÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã…â€œRIA (Lista visual atual)
            if (_allTracks.Contains(trackApagada))
            {
                _allTracks.Remove(trackApagada);
                SincronizarVirtualListSize("AtualizacaoGrid"); // Atualiza a Grid
                lvTracks.Refresh();
                lblTrackCount.Text = _allTracks.Count.ToString() + " músicas";
            }

            Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Remocao TrackId={trackApagada.Id} Resultado=SUCESSO QuantidadeDepois={_allTracks.Count}");

            if (eraAEscolher)
            {
                if (_allTracks.Count == 0)
                {
                    Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Decisao ExisteProximaElegivel=False ProgramacaoAtiva={_player?.ProgramacaoAtiva ?? false}");
                    RetornarDaAEscolherAposRemocaoManual();
                }
                else if (_player != null)
                {
                    _player.AplicarRegraPularPulado = true;
                    if (eraFaixaAtual)
                    {
                        _player.SetPlaylist(_allTracks);
                        int proximoIndice = Math.Min(Math.Max(indiceRemovido, 0), _allTracks.Count - 1);
                        _player.PlayAutomatico(proximoIndice);
                    }
                    else
                    {
                        _player.AtualizarPlaylistPreservandoTrackAtual(_allTracks, _player.CurrentPlaybackTrackId);
                    }
                    SincronizarVirtualListSize("RemocaoManualAEscolher");
                    lvTracks?.Invalidate();
                    Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Decisao ExisteProximaElegivel=True ProgramacaoAtiva={_player.ProgramacaoAtiva}");
                }
            }

            // 4. LÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³gica de Sucesso ou Falha
            if (apagouFisicamente)
            {
                lblStatus.Text = "Música apagada do disco e da biblioteca.";
                lblStatus.ForeColor = Color.Yellow; // Destaque
            }
            else
            {
                // Se falhou no disco, insere na tabela de contingÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âªncia
                _trackRepo.AdicionarParaApagarDepois(_trackComErroAtual.FilePath, _trackComErroAtual.BandName);

                lblStatus.Text = "Arquivo bloqueado. Marcada em 'ApagarMusicas' para exclusão futura.";
                lblStatus.ForeColor = Color.Orange;
            }

            // 5. Esconde o botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o e limpa a variÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡vel
            btnApagarErro.Visible = false;
            _trackComErroAtual = null;
        }

        private void RetornarDaAEscolherAposRemocaoManual()
        {
            int destino = 0;
            bool programacaoAtiva = _player?.ProgramacaoAtiva ?? false;
            if (programacaoAtiva)
            {
                int? programadaAgora = _player.ObterPlaylistProgramadaAtual();
                if (programadaAgora.HasValue && TryObterPlaylistNormalTocavel(programadaAgora.Value, out _, out _))
                    destino = programadaAgora.Value;
            }

            if (destino <= 0)
            {
                var candidatos = new[]
                {
                    _ultimaPlaylistNormalId,
                    _iniService.ReadInt("Player", "LastNormalPlaylistId", 0),
                    _contextoProgramacao?.PlaylistId ?? 0,
                    _playlistOrigemAEscolherId
                }.Where(id => id > 0).Distinct();
                foreach (int candidato in candidatos)
                {
                    if (TryObterPlaylistNormalTocavel(candidato, out _, out _))
                    {
                        destino = candidato;
                        break;
                    }
                }
            }

            if (destino <= 0)
            {
                Debug.WriteLine("[AE-REMOCAO-MANUAL] Evento=Falha Etapa=Destino Motivo=NenhumaPlaylistNormalTocavel");
                lblStatus.Text = "AEscolher ficou vazia; não há playlist normal reproduzível disponível.";
                lblStatus.ForeColor = Color.Orange;
                return;
            }

            Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Retorno Motivo=UltimaFaixaRemovida PlaylistDestinoId={destino}");
            _modoEscolhaAtivo = false;
            _playlistSaidaManualAEscolherId = -1;
            _restauracaoInicialProtecaoAtiva = false;
            InvalidarNavegacaoBidirecionalAEscolher("RemocaoManualUltimaFaixa");
            _player?.PararPorRemocaoManual("UltimaFaixaAEscolherApagada");
            _currentPlaylistId = destino;
            _iniService.Write("Player", "LastPlaylistId", destino.ToString());
            LoadPlaylist(destino);
            SelecionarPlaylistLateralPorId(destino);
            AtualizarIndicadorProximaProgramacao();

            if (_allTracks != null && _allTracks.Count > 0 && _player != null)
            {
                _player.PlayAutomatico(0);
                Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Resultado Sucesso=True PlaylistAtualId={_currentPlaylistId} TrackExecutado={_player.CurrentPlaybackTrackId?.ToString() ?? "null"}");
            }
            else
                Debug.WriteLine($"[AE-REMOCAO-MANUAL] Evento=Falha Etapa=Reproducao Motivo=DestinoSemFaixas PlaylistAtualId={_currentPlaylistId}");
        }

        #endregion

        #region Listas

        private void CarregarPlaylistParaTocar(Playlist playlist)
        {
            if (playlist != null)
            {
                CapturarOrigemAntesDeEntrarAEscolher(playlist.Id);
                if (!EhPlaylistAEscolher(playlist.Name))
                {
                    _ultimaPlaylistNormalId = playlist.Id;
                    _iniService.Write("Player", "LastNormalPlaylistId", playlist.Id.ToString());
                    _playlistSaidaManualAEscolherId = -1;
                }
            }

            CancelarRetornoAEscolherAposScan();
            InvalidarNavegacaoBidirecionalAEscolher("SelecaoManualPlaylist");
            try
            {
                _player?.CancelarRetornoProgramacao();
                // 1. Salva no INI que agora queremos ver esta playlist
                _iniService.Write("Player", "LastPlaylistId", playlist.Id.ToString());

                // 2. Feedback visual rÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡pido (opcional)
                lblStatus.Text = $"Carregando playlist: {playlist.Name}...";

                // 3. Recarrega a tela principal
                // O LoadPlaylist vai ler o ID que acabamos de gravar no INI
                LoadPlaylist();

                // 4. (Opcional) Se vocÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âª quiser que comece a tocar a primeira mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica da nova lista automaticamente:

                if (_allTracks.Count > 0)
                {
                    if (EhPlaylistAEscolher(playlist.Name) && !_aEscolherIniciadaNestaExecucao)
                    {
                        IniciarPrimeiraFaixaAEscolher("SelecaoManualPlaylist");
                    }
                    else
                    {
                        _player.PlayAutomatico(0);
                    }
                }
                else if (EhPlaylistAEscolher(playlist.Name))
                {
                    Debug.WriteLine("[AE-PRIMEIRA-ENTRADA] Evento=Falha Origem=SelecaoManualPlaylist Motivo=ListaVazia");
                }

            }
            catch (Exception ex)
            {
                MessageBox.Show($"Erro ao carregar playlist: {ex.Message}");
            }
        }

        private void btnBandas_Click(object sender, EventArgs e)
        {
            if (_modoTrocaBandaAtivo || _modoEscolhendoProximaLista || _modoMesclagemPlaylistsAtivo)
            {
                return;
            }

            if (_painelLateralMostrandoBandas)
            {
                MostrarListasNoPainelLateral();
            }
            else
            {
                MostrarBandasNoPainelLateral();
            }
        }

        private void MostrarBandasNoPainelLateral()
        {
            _painelLateralMostrandoBandas = true;
            LimparBuscaIncrementalBandas();
            btnBandas.Text = "Listas";

            _clbPlaylistsLateral.Items.Clear();
            _clbPlaylistsLateral.ShowCheckboxes = false;
            _clbPlaylistsLateral.DisplayMember = "Name";
            _clbPlaylistsLateral.BackColor = Color.FromArgb(45, 45, 48);
            _clbPlaylistsLateral.HighlightIndex = -1;

            _lblTituloLateral.Text = "Bandas";
            _lblTituloLateral.BackColor = Color.FromArgb(45, 45, 48);
            _lblTituloLateral.ForeColor = Color.White;

            if (_pnlBotoesLateral != null)
            {
                _pnlBotoesLateral.Visible = false;
            }

            LoadBandasLateral();
        }

        private void MostrarListasNoPainelLateral()
        {
            _painelLateralMostrandoBandas = false;
            LimparBuscaIncrementalBandas();
            btnBandas.Text = "Bandas";

            _clbPlaylistsLateral.ShowCheckboxes = true;
            _clbPlaylistsLateral.HighlightIndex = -1;
            _clbPlaylistsLateral.DisplayMember = "Name";
            _clbPlaylistsLateral.BackColor = Color.FromArgb(45, 45, 48);

            _lblTituloLateral.Text = "Playlists";
            _lblTituloLateral.BackColor = Color.FromArgb(45, 45, 48);
            _lblTituloLateral.ForeColor = Color.White;

            if (_pnlBotoesLateral != null)
            {
                _pnlBotoesLateral.Visible = true;
            }

            if (lvTracks.SelectedIndices.Count > 0)
            {
                int index = lvTracks.SelectedIndices[0];
                if (index >= 0 && index < _allTracks.Count)
                {
                    AtualizarPainelLateral(_allTracks[index]);
                    return;
                }
            }

            LoadPlaylistsLateral();
        }

        private void LoadBandasLateral()
        {
            try
            {
                CarregandoListas = true;
                _clbPlaylistsLateral.Items.Clear();

                foreach (var banda in _trackRepo.GetAllBands())
                {
                    _clbPlaylistsLateral.Items.Add(banda);
                }
            }
            catch (Exception ex)
            {
                LogService.GravarErro("Erro ao carregar bandas lateral", ex);
            }
            finally
            {
                CarregandoListas = false;
            }
        }

        private void _clbPlaylistsLateral_KeyPress(object sender, KeyPressEventArgs e)
        {
            if (!_painelLateralMostrandoBandas || char.IsControl(e.KeyChar))
                return;

            if (char.IsLetterOrDigit(e.KeyChar) ||
                (char.IsWhiteSpace(e.KeyChar) && _buscaIncrementalBandas.Length > 0))
            {
                ProcessarTeclaBuscaIncrementalBandas(e.KeyChar);
                e.Handled = true;
            }
        }

        private void ProcessarTeclaBuscaIncrementalBandas(Keys tecla)
        {
            if (tecla != Keys.Back)
                return;

            if (BuscaIncrementalBandasExpirou())
                _buscaIncrementalBandas = string.Empty;
            else if (_buscaIncrementalBandas.Length > 0)
                _buscaIncrementalBandas = _buscaIncrementalBandas.Substring(0, _buscaIncrementalBandas.Length - 1);

            _dataUltimaTeclaBuscaBandas = DateTime.UtcNow;
            PosicionarNaBandaPorPrefixo(_buscaIncrementalBandas);
        }

        private void ProcessarTeclaBuscaIncrementalBandas(char caractere)
        {
            if (BuscaIncrementalBandasExpirou())
                _buscaIncrementalBandas = string.Empty;

            _buscaIncrementalBandas += caractere;
            _dataUltimaTeclaBuscaBandas = DateTime.UtcNow;
            PosicionarNaBandaPorPrefixo(_buscaIncrementalBandas);
        }

        private bool BuscaIncrementalBandasExpirou()
        {
            return _dataUltimaTeclaBuscaBandas == DateTime.MinValue ||
                (DateTime.UtcNow - _dataUltimaTeclaBuscaBandas).TotalMilliseconds > TimeoutBuscaIncrementalBandasMs;
        }

        private void LimparBuscaIncrementalBandas()
        {
            _buscaIncrementalBandas = string.Empty;
            _dataUltimaTeclaBuscaBandas = DateTime.MinValue;
        }

        private void PosicionarNaBandaPorPrefixo(string prefixo)
        {
            if (!_painelLateralMostrandoBandas || string.IsNullOrEmpty(prefixo))
                return;

            string prefixoNormalizado = NormalizarTextoBuscaBandas(prefixo);
            for (int i = 0; i < _clbPlaylistsLateral.Items.Count; i++)
            {
                if (!(_clbPlaylistsLateral.Items[i] is Band banda))
                    continue;

                if (!NormalizarTextoBuscaBandas(banda.Name).StartsWith(prefixoNormalizado, StringComparison.Ordinal))
                    continue;

                _clbPlaylistsLateral.SelectedIndex = i;
                _clbPlaylistsLateral.TopIndex = i;
                _clbPlaylistsLateral.Focus();
                return;
            }
        }

        private static string NormalizarTextoBuscaBandas(string texto)
        {
            if (string.IsNullOrEmpty(texto))
                return string.Empty;

            string decomposicao = texto.Trim().Normalize(System.Text.NormalizationForm.FormD);
            var resultado = new System.Text.StringBuilder(decomposicao.Length);
            foreach (char caractere in decomposicao)
            {
                if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(caractere) !=
                    System.Globalization.UnicodeCategory.NonSpacingMark)
                {
                    resultado.Append(char.ToUpperInvariant(caractere));
                }
            }

            return resultado.ToString().Normalize(System.Text.NormalizationForm.FormC);
        }

        private void CarregarBandaParaTocar(Band banda)
        {
            CancelarRetornoAEscolherAposScan();
            if (banda == null || banda.Id <= 0) return;
            EncerrarListaTemporariaPais("TROCA_CONTEXTO");

            try
            {
                _player?.CancelarRetornoProgramacao();
                lblStatus.Text = $"Carregando banda: {banda.Name}...";
                lblStatus.ForeColor = Color.LightGray;

                if (lblPlaylistTitle != null)
                {
                    lblPlaylistTitle.Text = banda.Name.ToUpper();
                }

                var tracksDoBanco = _trackRepo.GetTracksByBand(banda.Id);

                _allTracks = tracksDoBanco?
                    .Where(t => t.Duration.TotalSeconds > 0)
                    .ToList() ?? new List<Track>();
                _listaAtualEhBanda = true;

                Debug.WriteLine($"[GRID STATE][Band] total={_allTracks.Count} cinza={_allTracks.Count(t => DeveMostrarCinzaPorPular(t))}");
                _tracksComPularAlteradoNaSessao.Clear();

                if (_player != null)
                {
                    _player.CurrentPlaylistId = -1;
                    _player.AplicarRegraPularPulado = false;
                    Debug.WriteLine($"[PULAR] Banda AplicarRegraPularPulado={_player.AplicarRegraPularPulado}");
                    _player.SetPlaylist(_allTracks);
                }

                if (lvTracks != null)
                {
                    ConfigurarColunasGrid();
                    SincronizarVirtualListSize("AtualizacaoGrid");
                    lvTracks.Invalidate();
                }

                if (lblTrackCount != null)
                {
                    lblTrackCount.Text = $"{_allTracks.Count} músicas encontradas";
                }

                AtualizarStatusCue();

                if (_allTracks.Count > 0 && _player != null)
                {
                    _player.PlayAutomatico(0);
                    lblStatus.Text = $"Tocando banda: {banda.Name}";
                    lblStatus.ForeColor = Color.LightGreen;
                }
                else
                {
                    lblStatus.Text = $"A banda '{banda.Name}' não possui músicas disponíveis.";
                    lblStatus.ForeColor = Color.Orange;
                }
            }
            catch (Exception ex)
            {
                LogService.GravarErro("CarregarBandaParaTocar", ex);
                MessageBox.Show($"Erro ao carregar banda: {ex.Message}");
            }
        }

        #endregion

        private void Player_SolicitarRetornoNormalAposFimNatural(object sender, int ignorado)
        {
            if (InvokeRequired)
            {
                Invoke(new Action(() => Player_SolicitarRetornoNormalAposFimNatural(sender, ignorado)));
                return;
            }

            var candidatos = new[]
            {
                _ultimaPlaylistNormalId,
                _iniService.ReadInt("Player", "LastNormalPlaylistId", 0),
                _iniService.ReadInt("Player", "LastPlaylistId", 0),
                _contextoProgramacao?.PlaylistId ?? 0,
                _playlistOrigemAEscolherId
            }.Where(id => id > 0).Distinct();

            int destino = 0;
            foreach (int candidato in candidatos)
            {
                if (TryObterPlaylistNormalTocavel(candidato, out _, out _))
                {
                    destino = candidato;
                    break;
                }
            }

            if (destino <= 0)
            {
                Debug.WriteLine("[AE-RETORNO-PROGRAMACAO] Evento=Falha Etapa=FallbackNormal Motivo=NenhumaPlaylistNormalElegivel");
                lblStatus.Text = "AEscolher terminou, mas não há playlist normal reproduzível para continuar.";
                lblStatus.ForeColor = Color.Orange;
                return;
            }

            Debug.WriteLine($"[AE-RETORNO-PROGRAMACAO] Evento=Decisao ProgramacaoAtiva={_player?.ProgramacaoAtiva ?? false} PlaylistProgramadaAgora=null PlaylistOrigem={_currentPlaylistId} DestinoFallback={destino}");
            _modoEscolhaAtivo = false;
            _playlistSaidaManualAEscolherId = -1;
            _restauracaoInicialProtecaoAtiva = false;
            InvalidarNavegacaoBidirecionalAEscolher("FimNaturalAEscolher");
            _currentPlaylistId = destino;
            _iniService.Write("Player", "LastPlaylistId", destino.ToString());
            LoadPlaylist();
            AtualizarIndicadorProximaProgramacao();

            if (_allTracks != null && _allTracks.Count > 0 && _player != null)
            {
                _player.PlayAutomatico(0);
                Debug.WriteLine($"[AE-RETORNO-PROGRAMACAO] Evento=Resultado Sucesso=True PlaylistAtualId={_currentPlaylistId} TrackExecutado={_player.CurrentPlaybackTrackId?.ToString() ?? "null"}");
            }
            else
            {
                Debug.WriteLine($"[AE-RETORNO-PROGRAMACAO] Evento=Falha Etapa=Reproducao Motivo=PlaylistSemFaixasTocaveis PlaylistAtualId={_currentPlaylistId}");
            }
        }

        private void Player_SolicitarTrocaDePlaylist(object sender, int novaListaId)
        {
            if (!_startupPlaylistResolvido)
            {
                Debug.WriteLine($"[STARTUP-PLAYLIST] Evento=CallbackIgnorado PlaylistId={novaListaId} Motivo=DecisaoInicialAindaEmAndamento");
                return;
            }

            // Garante que a atualizaÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o da interface (ListView) ocorra na thread principal do Windows Forms
            if (this.InvokeRequired)
            {
                this.Invoke(new Action(() => Player_SolicitarTrocaDePlaylist(sender, novaListaId)));
                return;
            }

            CapturarOrigemAntesDeEntrarAEscolher(novaListaId);

            bool retornoAposFimNatural = _player?.RetornoAposFimNaturalEmAndamento == true;
            if (_trocaDeContextoEmAndamento && !retornoAposFimNatural)
            {
                Debug.WriteLine($"[MODO ESCOLHA] Troca automatica ignorada durante alternancia do botao. Lista solicitada={novaListaId}");
                return;
            }

            if (_modoEscolhaAtivo && !retornoAposFimNatural)
            {
                Debug.WriteLine($"[MODO ESCOLHA] Troca automatica da Programacao ignorada. Lista solicitada={novaListaId}");
                return;
            }

            if (retornoAposFimNatural)
            {
                if (!TryObterPlaylistNormalTocavel(novaListaId, out _, out string motivoPlaylistNatural))
                {
                    Debug.WriteLine($"[AE-RETORNO-PROGRAMACAO] Evento=Falha Etapa=Destino Motivo=PlaylistProgramadaInvalida:{motivoPlaylistNatural}");
                    Player_SolicitarRetornoNormalAposFimNatural(sender, 0);
                    return;
                }

                _modoEscolhaAtivo = false;
                _playlistSaidaManualAEscolherId = -1;
                InvalidarNavegacaoBidirecionalAEscolher("FimNaturalAEscolher");
            }

            if (_playlistSaidaManualAEscolherId > 0)
            {
                if (EhPlaylistAEscolher(_trackRepo.GetPlaylistName(novaListaId)))
                {
                    Debug.WriteLine($"[ESCOLHA-OFF] Evento=CallbackIgnorado PlaylistId={novaListaId} Motivo=ProgramacaoNaoPodeDesfazerSaidaManual");
                    return;
                }

                if (novaListaId == _playlistSaidaManualAEscolherId && novaListaId == _currentPlaylistId)
                {
                    Debug.WriteLine($"[ESCOLHA-OFF] Evento=CallbackIgnorado PlaylistId={novaListaId} Motivo=RetornoManualJaConcluido");
                    return;
                }

                if (novaListaId != _playlistSaidaManualAEscolherId)
                    _playlistSaidaManualAEscolherId = -1;
            }

            if (_restauracaoInicialAplicada
                && _restauracaoInicialProtecaoAtiva
                && novaListaId == _currentPlaylistId)
            {
                Debug.WriteLine($"[RESTORE-STARTUP] Evento=IgnorarTrocaDuplicada ListaId={novaListaId} Motivo=RetomadaJaAplicada");
                return;
            }
            if (novaListaId != _currentPlaylistId)
                _restauracaoInicialProtecaoAtiva = false;
            Debug.WriteLine($"[PROG/MAXVOL FLOW] SolicitarTrocaDePlaylist recebeu lista={novaListaId} currentPlaylist={_currentPlaylistId} currentTrackId={_player?.CurrentTrack?.Id.ToString() ?? "null"}");
            if (_player != null) _player.PersistirMedicaoMaxVolPendenteSeFimNatural("Player_SolicitarTrocaDePlaylist");

            if (novaListaId != _currentPlaylistId && ListaVisualAtualEhAEscolher())
                CancelarAvisoAEscolher30s("SAIDA_AESCOLHER");

            if (ParNavegacaoAEscolherValidoParaPlaylistAtual() && novaListaId != _currentPlaylistId)
            {
                InvalidarNavegacaoBidirecionalAEscolher("TrocaAutomaticaProgramacao");
            }

            // 1. Atualiza o ID da playlist atual e grava no INI
            _currentPlaylistId = novaListaId;
            _iniService.Write("Player", "LastPlaylistId", _currentPlaylistId.ToString());

            // 2. Recarrega a lista visualmente
            bool eraSolicitacaoInicial = !_restauracaoInicialJaTentada;
            Debug.WriteLine($"[PROG/MAXVOL FLOW] Depois LoadPlaylist lista={_currentPlaylistId} medicaoPendente={_player?.TemMedicaoMaxVolPendente}");
            LoadPlaylist();
            AtualizarIndicadorProximaProgramacao();

            if (eraSolicitacaoInicial && IgnorarAutoPlayInicial("ProgramacaoInicial"))
            {
                return;
            }

            // 3. Inicia a reproduÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o da primeira mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica da nova lista
            if (_allTracks.Count > 0 && _player != null)
            {
                Debug.WriteLine($"[PROG/MAXVOL FLOW] Antes PlayAutomatico novaLista={_currentPlaylistId} medicaoPendente={_player.TemMedicaoMaxVolPendente}");
                _player.PlayAutomatico(0);
                if (retornoAposFimNatural)
                    Debug.WriteLine($"[AE-RETORNO-PROGRAMACAO] Evento=Resultado Sucesso=True PlaylistAtualId={_currentPlaylistId} TrackExecutado={_player.CurrentPlaybackTrackId?.ToString() ?? "null"}");
            }
            else if (retornoAposFimNatural)
            {
                Debug.WriteLine($"[AE-RETORNO-PROGRAMACAO] Evento=Falha Etapa=Reproducao Motivo=PlaylistSemFaixasTocaveis PlaylistAtualId={_currentPlaylistId}");
            }
        }

        private void AddTrack(string filePath)
        {
            try
            {
                var file = TagLib.File.Create(filePath);
                string title = !string.IsNullOrEmpty(file.Tag.Title) ? file.Tag.Title : Path.GetFileNameWithoutExtension(filePath);
                string band = !string.IsNullOrEmpty(file.Tag.FirstAlbumArtist) ? file.Tag.FirstAlbumArtist : "Desconhecido";
                TimeSpan duration = file.Properties.Duration;

                int bandId = _trackRepo.GetOrInsertBand(band);
                int trackId = _trackRepo.AddTrack(new Track
                {
                    Title = title,
                    BandId = bandId,
                    FilePath = filePath,
                    Duration = duration
                });

                _trackRepo.AddTrackToPlaylist(_currentPlaylistId, trackId);
            }
            catch (Exception ex)
            {
                // Ignora erros silenciosamente
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _scrollLockRegistered = RegisterHotKey(Handle, HotkeyScrollLockId, 0, VkScroll);
            Debug.WriteLine(_scrollLockRegistered
                ? "[ATALHO] ScrollLock registrado"
                : "[ATALHO] ScrollLock falha ao registrar");
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (_scrollLockRegistered)
            {
                UnregisterHotKey(Handle, HotkeyScrollLockId);
                _scrollLockRegistered = false;
                Debug.WriteLine("[ATALHO] ScrollLock unregister");
            }

            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmHotkey && m.WParam.ToInt32() == HotkeyScrollLockId)
            {
                RestaurarJanelaPorScrollLock();
                return;
            }

            // Etapa 7: clique no icone do XP3 enquanto a AppBar estiver minimizada:
            // o primeiro clique reativa a AppBar em vez de restaurar a janela principal.
            if (m.Msg == WmSyscommand && (m.WParam.ToInt32() & 0xFFF0) == ScRestore)
            {
                if (AppBarEstaMinimizada())
                {
                    ReativarAppBarPeloIcone();
                    return;
                }
            }

            base.WndProc(ref m);
        }

        private void RestaurarJanelaPorScrollLock()
        {
            if (WindowState != FormWindowState.Minimized)
            {
                Debug.WriteLine("[ATALHO] ScrollLock ignorado; janela nao minimizada");
                return;
            }

            Show();
            ShowInTaskbar = true;
            WindowState = FormWindowState.Normal;
            BringToFront();
            Activate();
            Focus();
            Debug.WriteLine("[ATALHO] ScrollLock restaurou janela minimizada");
        }

        // Etapa 7: a AppBar esta aberta, porem sem reservar area (janela comum).
        private bool AppBarEstaMinimizada()
        {
            return _appBarVisualizer != null
                && !_appBarVisualizer.IsDisposed
                && _appBarVisualizer.EstaMinimizada;
        }

        // Etapa 7: primeiro clique no icone restaura o modo AppBar e mantem a principal minimizada.
        private void ReativarAppBarPeloIcone()
        {
            if (_appBarVisualizer == null || _appBarVisualizer.IsDisposed)
                return;

            System.Diagnostics.Debug.WriteLine("[APPBAR] Icone reativa AppBar");
            _appBarVisualizer.ReativarAppBar();

            // A janela principal continua minimizada enquanto a AppBar estiver ativa.
            OcultarJanelaPrincipalComoFullScreen();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SalvarUltimaReproducao();
            FecharAppBarVisualizer();
            FecharMidiaFullscreen();
            if (_formAvisoAEscolher30s != null && !_formAvisoAEscolher30s.IsDisposed)
            {
                _formAvisoAEscolher30s.TopMost = false;
                _formAvisoAEscolher30s.Close();
                _formAvisoAEscolher30s.Dispose();
            }
            if (_trayIconXp3 != null)
            {
                _trayIconXp3.Visible = false;
                _trayIconXp3.Dispose();
                _trayIconXp3 = null;
            }
            Debug.WriteLine($"[AE-PERSIST] Evento=Fechamento ListaId={_currentPlaylistId} TrackId={_player?.CurrentPlaybackTrackId?.ToString() ?? "null"} Tocando={_player?.IsPlaying ?? false} PosicaoMs={_player?.CurrentTime.TotalMilliseconds:0}");
            _iniService.Write("Player", "LastPlaylistId", _currentPlaylistId.ToString());
            _player.Dispose();
            base.OnFormClosing(e);
        }
        #region EventosDaLista

        private void LvTracks_DragDrop(object sender, DragEventArgs e)
        {
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            foreach (string file in files)
            {
                if (Path.GetExtension(file).ToLower() == ".mp3")
                {
                    AddTrack(file);
                }
            }
            LoadPlaylist();
        }

        private void lvTracks_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (lvTracks.SelectedIndices.Count > 0)
            {
                int index = lvTracks.SelectedIndices[0];
                // Verifica limites para evitar erro em modo virtual
                if (index >= 0 && index < _allTracks.Count)
                {
                    var trackSelecionada = _allTracks[index];
                    AtualizarPainelLateral(trackSelecionada);
                }
            }
        }

        private void AtualizarPainelLateral(Track track, int? idParaMarcar = null)
        {
            if (track == null) return;
            if (_modoTrocaBandaAtivo) return;
            if (_modoMesclagemPlaylistsAtivo) return;
            if (_painelLateralMostrandoBandas) return;

            this.CarregandoListas = true;
            _trackEmEdicao = track;
            _clbPlaylistsLateral.ShowCheckboxes = true;
            _clbPlaylistsLateral.HighlightIndex = -1;
            _clbPlaylistsLateral.DisplayMember = "Name";

            if (_pnlBotoesLateral != null)
            {
                _pnlBotoesLateral.Visible = true;
            }

            // 1. Limpa a lista e reinicia os checks
            _clbPlaylistsLateral.Items.Clear();
            _clbPlaylistsLateral.ClearChecked(); // MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©todo que adicionamos no BigCheckedListBox

            // 2. Adiciona a opÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o de nova lista (sempre desmarcada por padrÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o)
            _clbPlaylistsLateral.Items.Add("Adicionar em nova lista");
            // NÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o precisamos chamar SetItemChecked aqui pois o padrÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© desmarcado

            // 3. Busca as playlists do banco
            var todas = _trackRepo.GetAllPlaylists().OrderBy(p => p.Name).ToList();
            var atuais = _trackRepo.GetPlaylistsByMusicaId(track.Id);

            foreach (var p in todas)
            {
                // Adiciona o objeto da playlist ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â  lista
                int index = _clbPlaylistsLateral.Items.Add(p);

                // Verifica se esta playlist deve estar marcada
                bool deveMarcar = atuais.Any(a => a.Id == p.Id) || (idParaMarcar.HasValue && p.Id == idParaMarcar.Value);

                if (deveMarcar)
                {
                    _clbPlaylistsLateral.SetItemChecked(index, true);
                }
            }

            // --- REGRAS DOS BOTÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¢ES ---
            _btnCopiarLat.Enabled = false;
            _btnCopiarLat.BackColor = Color.DimGray;

            _btnMoverLat.Enabled = true;
            _btnMoverLat.BackColor = Color.LightBlue;

            _btnExcluirLat.Enabled = true;
            _btnExcluirLat.BackColor = Color.Salmon;

            this.CarregandoListas = false;
        }

        private void LvTracks_ColumnClick(object sender, ColumnClickEventArgs e)
        {
            // Verifica qual coluna foi clicada
            // 0 = MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica, 1 = Banda, 2 = Tempo
            if (e.Column == 3) // Coluna TEMPO
            {
                // Ordena a lista principal usando a DuraÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o (Do menor para o maior)
                _allTracks.Sort((a, b) => a.Duration.CompareTo(b.Duration));

                // Se quisesse inverter (maior pro menor), seria:
                // _allTracks.Sort((a, b) => b.Duration.CompareTo(a.Duration));

                // Como ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â© VirtualMode, basta dar Refresh para a tela ler a lista na nova ordem
                lvTracks.Refresh();
            }

            // Opcional: Ordenar por Nome da MÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica (Coluna 0)
            else if (e.Column == 1)
            {
                _allTracks.Sort((a, b) => string.Compare(a.Title, b.Title));
                lvTracks.Refresh();
            }

            // Opcional: Ordenar por Banda (Coluna 1)
            else if (e.Column == 2)
            {
                _allTracks.Sort((a, b) => string.Compare(a.BandName, b.BandName));
                lvTracks.Refresh();
            }
        }

        private void lvTracks_RetrieveVirtualItem(object sender, RetrieveVirtualItemEventArgs e)
        {
            try
            {
                int count = _allTracks == null ? 0 : _allTracks.Count;
                if (e.ItemIndex < 0 || e.ItemIndex >= count)
                {
                    e.Item = CriarItemGridVazio(e.ItemIndex);

                    if (e.ItemIndex >= count && lvTracks != null && lvTracks.VirtualListSize != count && !_corrigirVirtualSizeAgendada && IsHandleCreated)
                    {
                        _corrigirVirtualSizeAgendada = true;
                        int versao = _versaoCargaGrid;
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                if (versao != _versaoCargaGrid)
                                {
                                    _corrigirVirtualSizeAgendada = false;
                                    Debug.WriteLine("[GRID/SYNC] Correção de VirtualListSize ignorada por versao antiga");
                                    return;
                                }

                                _corrigirVirtualSizeAgendada = false;
                                SincronizarVirtualListSize("RetrieveVirtualItem fora do range");
                                if (lvTracks != null && !lvTracks.IsDisposed)
                                    lvTracks.Invalidate();
                            }));
                        }
                        catch (InvalidOperationException)
                        {
                            _corrigirVirtualSizeAgendada = false;
                        }
                    }

                    if (!_virtualSizeDivergenciaLogada)
                    {
                        _virtualSizeDivergenciaLogada = true;
                        Debug.WriteLine($"[GRID/ERRO] RetrieveVirtualItem fora do range index={e.ItemIndex} count={count} virtual={lvTracks?.VirtualListSize ?? -1} correçãoAgendada={_corrigirVirtualSizeAgendada}");
                    }
                    return;
                }

                var track = _allTracks[e.ItemIndex];
                if (track == null)
                {
                    e.Item = CriarItemGridVazio(e.ItemIndex);
                    Debug.WriteLine($"[GRID/ERRO] Track null index={e.ItemIndex}");
                    return;
                }
            if (DeveMostrarCinzaPorPular(track) && e.ItemIndex < 5)
            {

            }

            if (track.MaxVol.HasValue && e.ItemIndex < 20)
            {

            }

            // --- PREENCHIMENTO DAS COLUNAS ---
            ListViewItem item = new ListViewItem(TrackTemMaxVolValido(track) ? "N" : string.Empty); // Coluna 0: N
            item.SubItems.Add(track.Title);                                    // Coluna 1: MÃƒÂºsica
            item.SubItems.Add(track.BandName);                                 // Coluna 2: Banda
            item.SubItems.Add(track.Duration.ToString(@"mm\:ss"));             // Coluna 3: Tempo
            item.SubItems.Add(AlgarismoGrid(track.Vez));                       // Coluna 4: T
            item.SubItems.Add(AlgarismoGrid(track.Pular));                     // Coluna 5: P
            item.SubItems.Add(AlgarismoGrid(track.Pulado));                    // Coluna 6: L
            string coluna7Texto = FormatarUltimaReproducao(track.UltimaConclusaoEm);
            item.SubItems.Add(coluna7Texto);   // Coluna 7: ÃƒÅ¡ltima vez
            if (_player != null && _player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id)
            {
            }
            item.SubItems.Add(track.PaisNome ?? string.Empty);                 // Coluna 8: PaÃƒÂ­s
            item.SubItems.Add(FormatarMaxVol(track.MaxVol));                   // Coluna 9: MaxVol
            item.SubItems.Add(FormatFatorGrid(track.FatorPosicaoLista));       // Coluna 10: FatLista
            item.SubItems.Add(FormatFatorGrid(track.FatorExecucoesSemana));    // Coluna 11: FatSemana
            item.SubItems.Add(FormatFatorGrid(track.FatorOrdenacaoFinal));     // Coluna 12: FatFinal
            item.UseItemStyleForSubItems = false;

            if (_tracksComPularAlteradoNaSessao.Contains(track.Id))
            {
                item.SubItems[5].Font = new Font(lvTracks.Font, FontStyle.Bold);
            }

            // --- LÃƒâ€œGICA DE DESTAQUE (CORES E FONTES) ---
            // Verifica se esta linha corresponde ÃƒÂ  mÃƒÂºsica que estÃƒÂ¡ tocando agora
            bool estaTocando = (_player.CurrentTrack != null && _player.CurrentTrack.Id == track.Id);
            bool retirarDepois = EstaMarcadaParaRetirarDepoisDeTocar(track);
            bool apagarDepois = EstaMarcadaParaApagarDepoisDeTocar(track);
            bool temEqualizacao = track.TemEqualizacao;

            if (estaTocando && apagarDepois)
            {
                item.BackColor = Color.FromArgb(220, 80, 80);
                item.ForeColor = Color.White;
                item.Font = new Font(lvTracks.Font, FontStyle.Bold | FontStyle.Italic);
            }
            else if (estaTocando && retirarDepois)
            {
                item.BackColor = Color.Gold;
                item.ForeColor = Color.Black;
                item.Font = new Font(lvTracks.Font, FontStyle.Bold | FontStyle.Italic);
            }
            else if (estaTocando && temEqualizacao)
            {
                item.BackColor = Color.FromArgb(30, 30, 30);
                item.ForeColor = Color.DarkOrange;
                item.Font = new Font(lvTracks.Font, FontStyle.Bold | FontStyle.Underline);
            }
            else if (estaTocando)
            {
                // FUNDO: Um verde claro bonito e suave (PaleGreen)
                item.BackColor = Color.FromArgb(152, 251, 152);

                // TEXTO: Preto (para dar leitura no fundo claro)
                item.ForeColor = Color.Black;

                // Estilo: Negrito para destacar mais
                item.Font = new Font(lvTracks.Font, FontStyle.Bold);
            }
            else if (apagarDepois)
            {
                item.BackColor = Color.FromArgb(85, 25, 25);
                item.ForeColor = Color.FromArgb(255, 210, 210);
                item.Font = new Font(lvTracks.Font, FontStyle.Italic);
            }
            else if (retirarDepois)
            {
                item.BackColor = Color.FromArgb(70, 45, 20);
                item.ForeColor = Color.FromArgb(255, 220, 160);
                item.Font = new Font(lvTracks.Font, FontStyle.Italic);
            }
            else if (temEqualizacao)
            {
                item.BackColor = Color.FromArgb(30, 30, 30);
                item.ForeColor = Color.DarkOrange;
                item.Font = new Font(lvTracks.Font, FontStyle.Bold | FontStyle.Underline);
            }
            else
            {
                // FUNDO: PadrÃƒÂ£o do seu tema (Escuro)
                item.BackColor = Color.FromArgb(30, 30, 30);

                // TEXTO: Branco
                item.ForeColor = Color.White;

                // Fonte normal
                item.Font = lvTracks.Font;
            }

            if (!estaTocando && DeveMostrarCinzaPorPular(track))
            {
                item.ForeColor = Color.Gray;
                foreach (ListViewItem.ListViewSubItem subItem in item.SubItems)
                {
                    subItem.ForeColor = Color.Gray;
                }
            }

            // O destaque da faixa atual prevalece sobre o cinza de Pular/Pulado.
            if (estaTocando)
            {
                AplicarCorLinha(item, Color.LightGreen, Color.Black);
            }
                // ----------------------------------

                e.Item = item;
            }
            catch (Exception ex)
            {
                e.Item = CriarItemGridErro(e.ItemIndex, ex);
                Debug.WriteLine($"[GRID/ERRO] RetrieveVirtualItem exception index={e.ItemIndex}: {ex.Message}");
            }
        }

        private void AplicarCorLinha(ListViewItem item, Color backColor, Color foreColor)
        {
            if (item == null)
                return;

            item.BackColor = backColor;
            item.ForeColor = foreColor;
            foreach (ListViewItem.ListViewSubItem subItem in item.SubItems)
            {
                subItem.BackColor = backColor;
                subItem.ForeColor = foreColor;
            }
        }

        private ListViewItem CriarItemGridVazio(int index)
        {
            ListViewItem item = new ListViewItem(string.Empty);
            int quantidadeColunas = lvTracks == null ? 13 : Math.Max(13, lvTracks.Columns.Count);
            while (item.SubItems.Count < quantidadeColunas)
                item.SubItems.Add(string.Empty);
            return item;
        }

        private ListViewItem CriarItemGridErro(int index, Exception ex)
        {
            ListViewItem item = CriarItemGridVazio(index);
            if (item.SubItems.Count > 1)
                item.SubItems[1].Text = "[erro ao carregar linha]";
            return item;
        }

        private bool TrackTemMaxVolValido(Track track)
        {
            return track != null
                && track.MaxVol.HasValue
                && !double.IsNaN(track.MaxVol.Value)
                && !double.IsInfinity(track.MaxVol.Value)
                && track.MaxVol.Value > 0d
                && track.MaxVol.Value < 10d;
        }

        private void AtualizarMaxVolDaGrid(int trackId, double maxVol)
        {
            if (trackId <= 0 || double.IsNaN(maxVol) || double.IsInfinity(maxVol) || maxVol <= 0d || maxVol >= 10d)
                return;

            int linhasAtualizadas = 0;
            int index = -1;
            foreach (var track in _allTracks)
            {
                if (track == null || track.Id != trackId)
                    continue;

                track.MaxVol = maxVol;
                linhasAtualizadas++;
                if (index < 0)
                    index = _allTracks.IndexOf(track);
            }

            if (_player != null && _player.CurrentTrack != null && _player.CurrentTrack.Id == trackId)
                _player.CurrentTrack.MaxVol = maxVol;

            if (_musicaAnterior != null && _musicaAnterior.Id == trackId)
                _musicaAnterior.MaxVol = maxVol;

            bool temN = index >= 0 && TrackTemMaxVolValido(_allTracks[index]);
            Debug.WriteLine($"[NORM/MAXVOL UI] TrackMaxVolMeasured trackId={trackId} maxVol={maxVol:0.###} linhasAtualizadas={linhasAtualizadas} index={index} temN={temN}");
            if (linhasAtualizadas == 0)
                Debug.WriteLine($"[NORM/MAXVOL UI] AVISO: trackId medido não encontrado em _allTracks trackId={trackId}");

            if (lvTracks != null && !lvTracks.IsDisposed)
            {
                if (index >= 0 && index < lvTracks.VirtualListSize)
                {
                    try
                    {
                        lvTracks.RedrawItems(index, index, true);
                    }
                    catch (ArgumentException)
                    {
                        // A invalidaÃƒÂ§ÃƒÂ£o abaixo continua sendo suficiente para a ListView virtual.
                    }
                }

                lvTracks.Invalidate();
            }
        }

        private string AlgarismoGrid(int valor)
        {
            if (valor < 0) return "0";
            return valor.ToString();
        }

        private string FormatarUltimaReproducao(DateTime? data)
        {
            return data.HasValue ? data.Value.ToString("dd/MM HH:mm") : "";
        }

        private string FormatarMaxVol(double? valor)
        {
            return valor.HasValue ? valor.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
        }

        private string FormatFatorGrid(double valor)
        {
            if (double.IsNaN(valor) || double.IsInfinity(valor))
            {
                return string.Empty;
            }

            valor = Math.Max(0.0, Math.Min(1.0, valor));
            return valor.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        }
        private bool DeveMostrarCinzaPorPular(Track track)
        {
            if (track == null || _listaAtualEhBanda) return false;
            return track.Pular > 0 && track.Pulado < track.Pular;
        }

        #endregion

        #region Menu

        private void AtualizarContadorDeMusicas()
        {
            // lvTracks.VirtualListSize ou _allTracks.Count representam o total atual
            lblTrackCount.Text = $"{_allTracks.Count} músicas";
        }

        private void LvTracks_MouseClick(object sender, MouseEventArgs e)
        {
            // Removida toda a lÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³gica que verificava o ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â­ndice da coluna 3.
            // O Windows Forms jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ cuida da seleÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o da linha automaticamente.
        }

        private void LimparSelecaoGridSegura()
        {
            if (lvTracks == null || lvTracks.IsDisposed)
                return;

            try
            {
                lvTracks.SelectedIndices.Clear();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[REMOVE FLOW] Falha ao limpar selecao da grid: {ex.Message}");
            }
        }
        private Track ObterTrackSelecionada()
        {
            if (lvTracks.SelectedIndices.Count == 0) return null;

            int index = lvTracks.SelectedIndices[0];
            if (index < 0 || index >= _allTracks.Count) return null;

            return _allTracks[index];
        }

        private bool EstaMarcadaParaRetirarDepoisDeTocar(Track track)
        {
            return track != null
                && _tracksMarcadasParaRemover.TryGetValue(track.Id, out int playlistId)
                && playlistId == _currentPlaylistId;
        }

        private bool EstaMarcadaParaApagarDepoisDeTocar(Track track)
        {
            return track != null
                && _tracksMarcadasParaApagar.TryGetValue(track.Id, out int playlistId)
                && playlistId == _currentPlaylistId;
        }

        private void AlternarRetiradaDepoisDeTocar()
        {
            var track = ObterTrackSelecionada();
            if (track == null) return;

            if (EstaMarcadaParaRetirarDepoisDeTocar(track))
            {
                _tracksMarcadasParaRemover.Remove(track.Id);
                lblStatus.Text = $"Remoção automática cancelada: {track.Title}";
                lblStatus.ForeColor = Color.Silver;
            }
            else
            {
                _tracksMarcadasParaApagar.Remove(track.Id);
                _tracksMarcadasParaRemover[track.Id] = _currentPlaylistId;
                lblStatus.Text = $"Será retirada ao terminar: {track.Title}";
                lblStatus.ForeColor = Color.Gold;
            }

            lvTracks.Refresh();
        }

        private void AlternarApagarDepoisDeTocar()
        {
            var track = ObterTrackSelecionada();
            if (track == null) return;

            if (EstaMarcadaParaApagarDepoisDeTocar(track))
            {
                _tracksMarcadasParaApagar.Remove(track.Id);
                lblStatus.Text = $"Apagar automático cancelado: {track.Title}";
                lblStatus.ForeColor = Color.Silver;
            }
            else
            {
                _tracksMarcadasParaRemover.Remove(track.Id);
                _tracksMarcadasParaApagar[track.Id] = _currentPlaylistId;
                lblStatus.Text = $"Será apagada ao terminar: {track.Title}";
                lblStatus.ForeColor = Color.IndianRed;
            }

            lvTracks.Refresh();
        }

        private bool RemoverMusicaMarcadaDepoisDeTocar(Track trackFinalizada, Track trackAtual)
        {
            if (trackFinalizada == null) return false;
            if (!_tracksMarcadasParaRemover.TryGetValue(trackFinalizada.Id, out int playlistIdMarcado)) return false;

            _tracksMarcadasParaRemover.Remove(trackFinalizada.Id);
            _tracksMarcadasParaApagar.Remove(trackFinalizada.Id);
            _trackRepo.RemoverMusicaDaLista(trackFinalizada.Id, playlistIdMarcado);
            AtualizarGridAposSaidaDaTrack(trackFinalizada, trackAtual);
            lblStatus.Text = $"Retirada da lista após tocar: {trackFinalizada.Title}";
            lblStatus.ForeColor = Color.Orange;
            return true;
        }

        private bool ApagarMusicaMarcadaDepoisDeTocar(Track trackFinalizada, Track trackAtual)
        {
            if (trackFinalizada == null) return false;
            if (!_tracksMarcadasParaApagar.TryGetValue(trackFinalizada.Id, out _)) return false;

            _tracksMarcadasParaApagar.Remove(trackFinalizada.Id);
            _tracksMarcadasParaRemover.Remove(trackFinalizada.Id);

            try
            {
                if (!string.IsNullOrWhiteSpace(trackFinalizada.FilePath) && File.Exists(trackFinalizada.FilePath))
                {
                    File.Delete(trackFinalizada.FilePath);
                }
            }
            catch (Exception ex)
            {
                LogService.GravarErro("ApagarMusicaMarcadaDepoisDeTocar", ex);
            }

            _trackRepo.RemoverMusicaDefinitivamente(trackFinalizada.Id);
            AtualizarGridAposSaidaDaTrack(trackFinalizada, trackAtual);
            lblStatus.Text = $"Música apagada após tocar: {trackFinalizada.Title}";
            lblStatus.ForeColor = Color.OrangeRed;
            return true;
        }

        private void AtualizarGridAposSaidaDaTrack(Track trackRemovida, Track trackAtual)
        {
            if (trackRemovida == null)
                return;

            var trackNaMemoria = _allTracks.FirstOrDefault(t => t != null && t.Id == trackRemovida.Id);
            if (trackNaMemoria != null)
                _allTracks.Remove(trackNaMemoria);

            int countDepois = _allTracks?.Count ?? 0;
            SincronizarVirtualListSize("AtualizacaoGrid");

            if (_player != null)
            {
                _player.SetPlaylist(_allTracks);
                if (trackAtual != null && countDepois > 0)
                {
                    int novoIndiceReal = _allTracks.FindIndex(t => t != null && t.Id == trackAtual.Id);
                    if (novoIndiceReal >= 0)
                        _player.AtualizarIndiceAposRemocao(novoIndiceReal);
                }
            }

            AtualizarContadorDeMusicas();
            if (countDepois == 0)
                LimparSelecaoGridSegura();
            if (lvTracks != null && !lvTracks.IsDisposed)
                lvTracks.Refresh();
        }

        #endregion

        #region Auxiliares

        private string ShowInputBox(string titulo, string prompt, string valorInicial = "")
        {
            Form promptForm = new Form()
            {
                Width = 300,
                Height = 150,
                FormBorderStyle = FormBorderStyle.FixedDialog,
                Text = titulo,
                StartPosition = FormStartPosition.CenterParent,
                MaximizeBox = false,
                MinimizeBox = false
            };
            Label lblText = new Label() { Left = 20, Top = 20, Text = prompt, Width = 250 };
            TextBox txtInput = new TextBox() { Left = 20, Top = 45, Width = 240, Text = valorInicial ?? string.Empty };
            Button btnOk = new Button() { Text = "OK", Left = 100, Width = 80, Top = 80, DialogResult = DialogResult.OK };
            Button btnCancel = new Button() { Text = "Cancelar", Left = 190, Width = 80, Top = 80, DialogResult = DialogResult.Cancel };

            promptForm.Controls.Add(lblText);
            promptForm.Controls.Add(txtInput);
            promptForm.Controls.Add(btnOk);
            promptForm.Controls.Add(btnCancel);
            promptForm.AcceptButton = btnOk;
            promptForm.CancelButton = btnCancel;

            return promptForm.ShowDialog() == DialogResult.OK ? txtInput.Text : null;
        }

        private string SanitizarNomePasta(string nome)
        {
            if (string.IsNullOrWhiteSpace(nome)) return "Playlist";

            string resultado = nome;
            foreach (char invalido in Path.GetInvalidFileNameChars())
            {
                resultado = resultado.Replace(invalido, '_');
            }

            return resultado.Trim();
        }

        private string MontarDestinoSemConflito(string pastaDestino, string arquivoOrigem)
        {
            string nomeBase = Path.GetFileNameWithoutExtension(arquivoOrigem);
            string extensao = Path.GetExtension(arquivoOrigem);
            string destino = Path.Combine(pastaDestino, nomeBase + extensao);
            int contador = 1;

            while (File.Exists(destino))
            {
                destino = Path.Combine(pastaDestino, $"{nomeBase} ({contador}){extensao}");
                contador++;
            }

            return destino;
        }

        private bool ArquivoEhValido(string path)
        {
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                    return fs.Length > 0;
            }
            catch { return false; }
        }

        #endregion

        private void AbrirVisualizador(int index)
        {
            // Este e o ponto de entrada original das visualizacoes Full.
            if (VisualizadorEstaNaAppBar())
            {
                _fullAbertoPelaAppBar = true;
            }

            // 1. PROTEÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¡ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O DE THREAD
            if (this.InvokeRequired)
            {
                this.BeginInvoke(new Action(() => AbrirVisualizador(index)));
                return;
            }

            if (_abrindoVisualizador)
            {
                return;
            }
            _abrindoVisualizador = true;

            Rectangle boundsAntigos = Rectangle.Empty;
            FormWindowState estadoAntigo = FormWindowState.Normal;
            bool estavaAberto = false;
            XP3.Visualizers.VisualizerBase visualizadorAntigo = null;
            int indiceAnterior = _currentVisualizerIndex;

            // 2. VERIFICAÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¡ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O DE ESTADO DO PLAYER
            bool estavaTocando = _player != null && _player.IsPlaying;

            if (index >= _visualizerTypesAtivos.Count) index = 0;
            if (index < 0) index = _visualizerTypesAtivos.Count - 1;
            _currentVisualizerIndex = index;

            // 3. FECHAMENTO DA JANELA ANTERIOR
            if (_visualizerWindow != null && !_visualizerWindow.IsDisposed)
            {
                estavaAberto = true;
                boundsAntigos = _visualizerWindow.Bounds;
                estadoAntigo = _visualizerWindow.WindowState;

                visualizadorAntigo = _visualizerWindow;
                visualizadorAntigo.FormClosed -= OnVisualizerClosed;
                _visualizerWindow = null;
            }

            // 4. CRIAÃƒÆ’Ã†â€™ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¡ÃƒÆ’Ã†â€™Ãƒâ€ Ã¢â‚¬â„¢O DA NOVA JANELA
            try
            {
                Type tipoParaCriar = _visualizerTypesAtivos[_currentVisualizerIndex];
                System.Diagnostics.Debug.WriteLine(
                    $"AbrirVisualizador: index={_currentVisualizerIndex}, total={_visualizerTypesAtivos.Count}, tipo={tipoParaCriar?.FullName}, base={AppDomain.CurrentDomain.BaseDirectory}, exe={Application.ExecutablePath}");
                var novoVisualizador = (XP3.Visualizers.VisualizerBase)Activator.CreateInstance(tipoParaCriar);

                novoVisualizador.ShowInTaskbar = false;
                novoVisualizador.TopMost = true;

                novoVisualizador.RequestNavigation += (s, direcao) =>
                {
                    this.BeginInvoke(new Action(() => AbrirVisualizador(_currentVisualizerIndex + direcao)));
                };

                novoVisualizador.FormClosed += OnVisualizerClosed;

                // 5. POSICIONAMENTO (Com a lÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â³gica de DEBUG restaurada)
                if (estavaAberto)
                {
                    // MantÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©m a posiÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o da janela anterior (transiÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o suave)
                    novoVisualizador.StartPosition = FormStartPosition.Manual;
                    novoVisualizador.Bounds = boundsAntigos;
                    novoVisualizador.WindowState = estadoAntigo;
                }
                else
                {
                    // Primeira abertura: Decide onde vai abrir
                    this._emTelaCheia = true;

                    // --- RECURSO RESTAURADO ---
                    // Detecta se estÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ rodando pelo Visual Studio (F5)
                    bool modoDebug = System.Diagnostics.Debugger.IsAttached;

                    if (modoDebug)
                    {
                        // MODO DEV: Abre na tela principal para facilitar o debug
                        novoVisualizador.StartPosition = FormStartPosition.CenterScreen;
                        novoVisualizador.WindowState = FormWindowState.Maximized;
                    }
                    else if (Screen.AllScreens.Length > 1)
                    {
                        // MODO VJ (ProduÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o): Manda para a segunda tela (Projetor/TV)
                        novoVisualizador.PosicionarNaSegundaTela();
                    }
                    else
                    {
                        // MODO MONITOR ÃƒÆ’Ã†â€™Ãƒâ€¦Ã‚Â¡NICO
                        novoVisualizador.WindowState = FormWindowState.Maximized;
                    }
                    // ---------------------------

                    OcultarJanelaPrincipalComoFullScreen();
                }

                novoVisualizador.Show();
                novoVisualizador.Activate();
                _visualizerWindow = novoVisualizador;

                if (_fullAbertoPelaAppBar && _appBarVisualizer != null && !_appBarVisualizer.IsDisposed)
                {
                    _appBarVisualizer.Hide();
                }


                if (visualizadorAntigo != null && !visualizadorAntigo.IsDisposed)
                {
                    this.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (!visualizadorAntigo.IsDisposed)
                            {
                                visualizadorAntigo.Close();
                            }
                        }
                        catch (Exception ex)
                        {
                            LogService.GravarErro("Fechar visualizador antigo", ex);
                        }
                    }));
                }

                // 6. DADOS E PLAYBACK
                if (_player.CurrentTrack != null)
                {
                    novoVisualizador.MostrarInfoMusica(_player.CurrentTrack.Title, _player.CurrentTrack.BandName);
                    AtualizarMidiaFullscreen(_player.CurrentTrack.Id);
                }
                else
                {
                    FecharMidiaFullscreen();
                }

                if (estavaTocando && !_player.IsPlaying)
                {
                    _player.TogglePlayPause();
                }
            }
            catch (Exception ex)
            {
                if (_visualizerWindow == null && visualizadorAntigo != null && !visualizadorAntigo.IsDisposed)
                {
                    _currentVisualizerIndex = indiceAnterior;
                    _visualizerWindow = visualizadorAntigo;
                    _visualizerWindow.FormClosed -= OnVisualizerClosed;
                    _visualizerWindow.FormClosed += OnVisualizerClosed;
                }

                Type tipoFalhou = null;
                if (_currentVisualizerIndex >= 0 && _currentVisualizerIndex < _visualizerTypesAtivos.Count)
                {
                    tipoFalhou = _visualizerTypesAtivos[_currentVisualizerIndex];
                }

                string tipoNome = tipoFalhou?.FullName ?? "(tipo desconhecido)";
                string mensagemDebug =
                    $"Erro ao criar visualizador: index={_currentVisualizerIndex}, total={_visualizerTypesAtivos.Count}, tipo={tipoNome}, base={AppDomain.CurrentDomain.BaseDirectory}, exe={Application.ExecutablePath}\n{ex}";
                System.Diagnostics.Debug.WriteLine(mensagemDebug);
                LogService.GravarErro("AbrirVisualizador", ex);

                if (tipoNome == "XP3.Visualizers.VisualizerRoblox")
                {
                    MessageBox.Show(
                        $"Erro ao abrir visualizador Roblox\n{ex.Message}\n{tipoNome}",
                        "Erro ao abrir visualizador Roblox",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                }
            }
            finally
            {
                _abrindoVisualizador = false;
            }
        }

        private void OnVisualizerClosed(object sender, FormClosedEventArgs e)
        {
            var visualizadorFechado = sender as XP3.Visualizers.VisualizerBase;
            if (visualizadorFechado != null && !ReferenceEquals(_visualizerWindow, visualizadorFechado))
            {
                return;
            }

            _emTelaCheia = false;
            _visualizerWindow = null;
            FecharMidiaFullscreen();

            if (_fullAbertoPelaAppBar)
            {
                _fullAbertoPelaAppBar = false;
                System.Diagnostics.Debug.WriteLine("[APPBAR] Full fechado");
                RetornarParaAppBarAposFull();
                return;
            }

            // Se o player estava minimizado, traz ele de volta para o estado ORIGINAL
            RestaurarJanelaPrincipalComoFullScreen();
        }

        private void chkToggleProg_CheckedChanged(object sender, EventArgs e)
        {
            // 1. Atualiza o estado no serviÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§o de ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡udio
            // O 'set' da propriedade ProgramacaoAtiva no AudioPlayerService jÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¡ chama o _progRepo.SalvarEstadoProgramacao.
            if (_player != null)
            {
                bool estavaEmProgramacao = _player.ProgramacaoAtiva;
                _player.ProgramacaoAtiva = chkToggleProg.Checked;

                if (chkToggleProg.Checked && !estavaEmProgramacao)
                {
                    if (_player.IsPlaying && _player.CurrentTrack != null)
                        _player.SolicitarRetornoProgramacao();
                    else
                        _player.ForcarVerificacaoProgramacao();
                }
                else if (!chkToggleProg.Checked)
                {
                    _player.CancelarRetornoProgramacao();
                }
            }

            // 2. Atualiza o visual do botÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o (Texto e Cor)
            AtualizarVisualBotaoAuto();
            AtualizarIndicadorProximaProgramacao();
        }

        private void AtualizarVisualBotaoAuto()
        {
            if (chkToggleProg.Checked)
            {
                chkToggleProg.Text = "ON";
                chkToggleProg.BackColor = System.Drawing.Color.DarkGreen;
            }
            else
            {
                chkToggleProg.Text = "OFF";
                chkToggleProg.BackColor = System.Drawing.Color.FromArgb(60, 60, 60);
            }
        }

        #region EdiÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£oDaGrid

        private void AtualizarVisualBotaoEqualizacao()
        {
            var btnEqualizacao = pnlControls.Controls["btnEqualizacao"] as Button;
            if (btnEqualizacao == null) return;

            if (EqualizacaoGeralStore.Ativa)
            {
                btnEqualizacao.BackColor = Color.DarkGreen;
                btnEqualizacao.FlatAppearance.BorderColor = Color.LightGreen;
                btnEqualizacao.FlatAppearance.BorderSize = 2;
            }
            else
            {
                btnEqualizacao.BackColor = Color.FromArgb(60, 60, 60);
                btnEqualizacao.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 90);
                btnEqualizacao.FlatAppearance.BorderSize = 1;
            }
        }

        private void AtualizarVisualBotaoNormalizacao()
        {
            var btnNormalizacao = pnlControls.Controls["btnNormalizacao"] as Button;
            if (btnNormalizacao == null) return;

            if (_player != null && _player.NormalizacaoAtiva)
            {
                btnNormalizacao.BackColor = Color.DarkBlue;
                btnNormalizacao.FlatAppearance.BorderColor = Color.LightSkyBlue;
                btnNormalizacao.FlatAppearance.BorderSize = 2;
            }
            else
            {
                btnNormalizacao.BackColor = Color.FromArgb(60, 60, 60);
                btnNormalizacao.FlatAppearance.BorderColor = Color.FromArgb(90, 90, 90);
                btnNormalizacao.FlatAppearance.BorderSize = 1;
            }
        }

        private void AtualizarVisualModoEscolha()
        {
            if (btnModoEscolha == null || btnModoEscolha.IsDisposed)
                return;

            bool parNavegacaoAtivo = ParNavegacaoAEscolherValidoParaPlaylistAtual();
            bool naAEscolherDoPar = parNavegacaoAtivo
                && _currentPlaylistId == _playlistAEscolherParId;
            bool naOrigemDoPar = parNavegacaoAtivo
                && _currentPlaylistId == _playlistOrigemAEscolherId;
            bool escolhaAtivaVisual = naAEscolherDoPar || _modoEscolhaAtivo;
            btnModoEscolha.Text = naOrigemDoPar && !naAEscolherDoPar
                ? "ESCOLHA ON"
                : "ESCOLHA OFF";
            btnModoEscolha.BackColor = escolhaAtivaVisual ? Color.DarkOrange : Color.FromArgb(60, 60, 60);
            btnModoEscolha.ForeColor = Color.White;
            btnModoEscolha.FlatAppearance.BorderColor = escolhaAtivaVisual ? Color.Orange : Color.FromArgb(90, 90, 90);
            btnModoEscolha.FlatAppearance.BorderSize = escolhaAtivaVisual ? 2 : 1;
            btnModoEscolha.Enabled = !_trocaDeContextoEmAndamento;
            _toolTipConfiguracao?.SetToolTip(
                btnModoEscolha,
                naOrigemDoPar ? "Retornar para AESCOLHER" : "Retornar para a lista de origem");
        }

        private void AtualizarVisibilidadeModoEscolha()
        {
            if (btnModoEscolha == null || btnModoEscolha.IsDisposed)
                return;

            bool parNavegacaoAtivo = ParNavegacaoAEscolherValidoParaPlaylistAtual();
            AtualizarVisualModoEscolha();
            bool listaAEscolher = ListaAtualEhAEscolher();
            bool contadorAprovadasVisivel = lblStatusCue != null
                && !lblStatusCue.IsDisposed
                && lblStatusCue.Visible
                && _statusAprovadasHojeVisivel;
            bool retornoParaAEscolherDisponivel = parNavegacaoAtivo
                && _currentPlaylistId == _playlistOrigemAEscolherId
                && AEscolherParPossuiFaixas();
            btnModoEscolha.Visible = _modoEscolhaAtivo
                || listaAEscolher
                || contadorAprovadasVisivel
                || retornoParaAEscolherDisponivel;
        }

        private void btnModoEscolha_Click(object sender, EventArgs e)
        {
            if (_trocaDeContextoEmAndamento)
                return;

            btnModoEscolha.Enabled = false;
            try
            {
                int playlistAntesDaTroca = _currentPlaylistId;
                bool estaNaAEscolher = ListaAtualEhAEscolher();
                if (_modoEscolhaAtivo || estaNaAEscolher)
                {
                    bool saiu = SairModoEscolha();
                    if (!saiu)
                        return;
                }
                else
                    EntrarModoEscolha();

                if (estaNaAEscolher)
                    AtualizarParNavegacaoAposSairDaAEscolher(playlistAntesDaTroca);
                else
                    AtualizarParNavegacaoAposEntrarNaAEscolher(playlistAntesDaTroca);
            }
            catch (Exception ex)
            {
                LogService.GravarErro("btnModoEscolha_Click", ex);
                lblStatus.Text = "Nao foi possivel alternar o Modo Escolha.";
                lblStatus.ForeColor = Color.Orange;
            }
            finally
            {
                AtualizarVisualModoEscolha();
                AtualizarVisibilidadeModoEscolha();
            }
        }

        private bool AEscolherParPossuiFaixas()
        {
            return _contextoEscolha != null
                && _contextoEscolha.PossuiEstado
                && _contextoEscolha.PlaylistId == _playlistAEscolherParId
                && _contextoEscolha.Tracks != null
                && _contextoEscolha.Tracks.Count > 0
                && (_contextoEscolha.TrackId < 0 || _contextoEscolha.Tracks.Any(track =>
                    track != null
                    && track.Id == _contextoEscolha.TrackId
                    && !string.IsNullOrWhiteSpace(track.FilePath)
                    && File.Exists(track.FilePath)));
        }

        private void InvalidarNavegacaoBidirecionalAEscolher(string motivo)
        {
            if (!_navegacaoBidirecionalAEscolherAtiva
                && _playlistOrigemAEscolherId < 0
                && _playlistAEscolherParId < 0)
            {
                return;
            }

            _navegacaoBidirecionalAEscolherAtiva = false;
            _playlistOrigemAEscolherId = -1;
            _playlistAEscolherParId = -1;
        }

        private void AtivarNavegacaoBidirecionalAEscolher(int playlistOrigemId, int playlistAEscolherId)
        {
            if (playlistOrigemId <= 0
                || playlistAEscolherId <= 0
                || playlistOrigemId == playlistAEscolherId)
            {
                InvalidarNavegacaoBidirecionalAEscolher("ParInvalido");
                return;
            }
            _playlistOrigemAEscolherId = playlistOrigemId;
            _playlistAEscolherParId = playlistAEscolherId;
            _navegacaoBidirecionalAEscolherAtiva = true;
        }

        private bool ParNavegacaoAEscolherValidoParaPlaylistAtual()
        {
            if (!_navegacaoBidirecionalAEscolherAtiva)
                return false;

            bool idsValidos = _playlistOrigemAEscolherId > 0
                && _playlistAEscolherParId > 0
                && _playlistOrigemAEscolherId != _playlistAEscolherParId;
            bool playlistAtualNoPar = _currentPlaylistId == _playlistOrigemAEscolherId
                || _currentPlaylistId == _playlistAEscolherParId;

            if (idsValidos && playlistAtualNoPar)
                return true;

            if (_trocaDeContextoEmAndamento)
                return false;

            InvalidarNavegacaoBidirecionalAEscolher("PlaylistForaDoPar");
            return false;
        }

        private void AtualizarParNavegacaoAposSairDaAEscolher(int playlistAEscolherId)
        {
            if (!ListaAtualEhAEscolher()
                && _contextoEscolha.PossuiEstado
                && _contextoEscolha.PlaylistId == playlistAEscolherId
                && _contextoProgramacao.PossuiEstado
                && _currentPlaylistId == _contextoProgramacao.PlaylistId)
            {
                AtivarNavegacaoBidirecionalAEscolher(_contextoProgramacao.PlaylistId, playlistAEscolherId);
            }
        }

        private void AtualizarParNavegacaoAposEntrarNaAEscolher(int playlistOrigemId)
        {
            if (ListaAtualEhAEscolher() && playlistOrigemId > 0 && _currentPlaylistId != playlistOrigemId)
                AtivarNavegacaoBidirecionalAEscolher(playlistOrigemId, _currentPlaylistId);
            else
                InvalidarNavegacaoBidirecionalAEscolher("FalhaEntrarAEscolher");
        }

        private void CarregarEstadoNormalizacao()
        {
            if (_iniService == null || _player == null)
                return;

            bool ativa = _iniService.Read("Normalizacao", "Ativa", "false")
                .Equals("true", StringComparison.OrdinalIgnoreCase);

            _player.NormalizacaoAtiva = ativa;
            _player.RecalcularNormalizacaoAtual();
        }

        private void SalvarEstadoNormalizacao(bool ativa)
        {
            if (_iniService == null)
                return;

            _iniService.Write("Normalizacao", "Ativa", ativa.ToString());
        }

        private void BtnNormalizacao_Click(object sender, EventArgs e)
        {
            if (_player == null)
                return;

            _player.NormalizacaoAtiva = !_player.NormalizacaoAtiva;
            _player.RecalcularNormalizacaoAtual();
            SalvarEstadoNormalizacao(_player.NormalizacaoAtiva);
            AtualizarVisualBotaoNormalizacao();
        }

        private void AjustarLayoutControlesInferiores()
        {
            if (pnlControls == null || pnlControls.IsDisposed)
                return;

            var btnEqualizacao = pnlControls.Controls["btnEqualizacao"] as Button;
            var btnNormalizacao = pnlControls.Controls["btnNormalizacao"] as Button;
            var btnConfiguracao = pnlControls.Controls["btnConfiguracao"] as Button;
            var btnMenosTeste = pnlControls.Controls["btnMenos"] as Button;

            if (btnConfiguracao == null || btnEqualizacao == null || btnNormalizacao == null || btnMenosTeste == null || btnModoEscolha == null)
                return;

            btnConfiguracao.Location = new Point(btnNext.Right + 10, btnNext.Top);
            btnConfiguracao.Size = new Size(50, btnNext.Height);
            btnConfiguracao.Visible = true;
            btnConfiguracao.Enabled = true;
            btnConfiguracao.BringToFront();

            btnEqualizacao.Location = new Point(btnConfiguracao.Right + 6, btnNext.Top);
            btnNormalizacao.Location = new Point(btnEqualizacao.Right + 6, btnEqualizacao.Top);
            btnNormalizacao.Size = new Size(60, btnEqualizacao.Height);
            btnNormalizacao.Visible = true;
            btnNormalizacao.Enabled = true;
            btnNormalizacao.BringToFront();

            btnMenosTeste.Location = new Point(btnNormalizacao.Right + 6, btnNext.Top);
            btnModoEscolha.Location = new Point(btnMenosTeste.Right + 6, btnNext.Top);
            btnModoEscolha.Size = new Size(100, btnEqualizacao.Height);
            btnModoEscolha.BringToFront();

            int statusLeft = btnModoEscolha.Right + 8;
            int rightLimit = btnBandas.Left - 8;
            int statusWidth = Math.Max(40, rightLimit - statusLeft);

            lblStatusCue.Location = new Point(statusLeft, 3);
            lblStatusCue.MaximumSize = new Size(statusWidth, 0);

            lblStatus.Location = new Point(statusLeft, 24);
            lblStatus.Size = new Size(statusWidth, lblStatus.Height);

            if (_pnlAvisoScanner != null && !_pnlAvisoScanner.IsDisposed)
            {
                _pnlAvisoScanner.Location = new Point(statusLeft, 2);
                _pnlAvisoScanner.Size = new Size(statusWidth, 56);

                int botoesLargura = _btnScannerAEscolherSim.Width + _btnScannerAEscolherNao.Width + 8;
                int botoesLeft = Math.Max(4, statusWidth - botoesLargura - 4);
                _btnScannerAEscolherSim.Location = new Point(botoesLeft, 15);
                _btnScannerAEscolherNao.Location = new Point(
                    _btnScannerAEscolherSim.Right + 8,
                    15);
                _lblAvisoScanner.Location = new Point(6, 4);
                _lblAvisoScanner.Size = new Size(
                    Math.Max(40, botoesLeft - 10),
                    48);
            }

            System.Diagnostics.Debug.WriteLine(
                $"[NORM UI] layout parent={btnNormalizacao.Parent?.Name} left={btnNormalizacao.Left} top={btnNormalizacao.Top} visible={btnNormalizacao.Visible} enabled={btnNormalizacao.Enabled}");
        }

        private void btnMenos_Click(object sender, EventArgs e)
        {
            AbrirOuAtivarAppBarVisualizer();
        }

        private AppBarVisualizer _appBarVisualizer;
        private int _ultimoPercentualAppBarLogado = -1;

        private bool _retomarReproducaoAoReativarAppBar;
        private int? _trackIdPausadoPeloAppBar;

        private void RetomarReproducaoPausadaPeloAppBar()
        {
            if (!_retomarReproducaoAoReativarAppBar)
                return;

            _retomarReproducaoAoReativarAppBar = false;
            int? trackId = _trackIdPausadoPeloAppBar;
            _trackIdPausadoPeloAppBar = null;

            if (_player != null && _player.CurrentTrack != null && trackId.HasValue
                && _player.CurrentTrack.Id == trackId.Value && _player.IsPaused)
            {
                _player.TogglePlayPause();
                AtualizarTextoBotaoPlay();
            }
        }

        private void AbrirOuAtivarAppBarVisualizer()
        {
            InicializarSpectrumSeNecessario();

            if (_appBarVisualizer == null || _appBarVisualizer.IsDisposed)
            {
                _appBarVisualizer = new AppBarVisualizer();
                _appBarVisualizer.AntesDeFechar += (s, e) => MoverVisualizerParaInicial();
                _appBarVisualizer.AbrirFullSolicitado += (s, e) => AbrirVisualizador(_currentVisualizerIndex);
                _appBarVisualizer.PausarMinimizarSolicitado += (s, e) =>
                {
                    bool estavaTocando = _player != null && _player.IsPlaying && _player.CurrentTrack != null;
                    _retomarReproducaoAoReativarAppBar = estavaTocando;
                    _trackIdPausadoPeloAppBar = estavaTocando ? (int?)_player.CurrentTrack.Id : null;
                    if (estavaTocando)
                        _player.TogglePlayPause();
                };
                _appBarVisualizer.Show();
            }
            else
            {
                if (_appBarVisualizer.EstaMinimizada)
                {
                    _appBarVisualizer.ReativarAppBar();
                    RetomarReproducaoPausadaPeloAppBar();
                }

                _appBarVisualizer.Activate();
            }

            MoverVisualizerParaAppBar();

            if (!_janelaOcultadaPelaAppBar)
            {
                _janelaOcultadaPelaAppBar = true;
                OcultarJanelaPrincipalComoFullScreen();
            }
        }

        private void FecharAppBarVisualizer()
        {
            _janelaOcultadaPelaAppBar = false;
            _retomarReproducaoAoReativarAppBar = false;
            _trackIdPausadoPeloAppBar = null;

            if (_appBarVisualizer != null && !_appBarVisualizer.IsDisposed)
            {
                _appBarVisualizer.Close();
                _appBarVisualizer.Dispose();
            }
        }

        // Move a ÃƒÅ¡NICA instÃƒÂ¢ncia do visualizador para dentro da AppBar.
        private void MoverVisualizerParaAppBar()
        {
            if (_appBarVisualizer == null || _appBarVisualizer.IsDisposed)
                return;

            InicializarSpectrumSeNecessario();
            Control visualizador = ObterVisualizadorAtivo();
            if (visualizador == null || visualizador.IsDisposed)
                return;
            if (visualizador.Parent == _appBarVisualizer.VisualizerHost)
                return;

            if (visualizador.Parent != null)
                visualizador.Parent.Controls.Remove(visualizador);

            _appBarVisualizer.VisualizerHost.Controls.Add(visualizador);
            visualizador.Dock = DockStyle.Fill;
            visualizador.BringToFront();
        }
        // Devolve a MESMA instÃƒÂ¢ncia para a janela Inicial, com o layout original.
        private void MoverVisualizerParaInicial()
        {
            InicializarSpectrumSeNecessario();
            Control visualizador = ObterVisualizadorAtivo();
            if (visualizador == null || visualizador.IsDisposed)
                return;

            if (visualizador is SpectrumControl)
                ((SpectrumControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoCordasControl)
                ((VisualizacaoCordasControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoOsciloscopioTriploControl)
                ((VisualizacaoOsciloscopioTriploControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoAuroraControl)
                ((VisualizacaoAuroraControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoMargaridasControl)
                ((VisualizacaoMargaridasControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoCristaisControl)
                ((VisualizacaoCristaisControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoHomenzinhosControl)
                ((VisualizacaoHomenzinhosControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoDancarinosControl)
                ((VisualizacaoDancarinosControl)visualizador).TituloMusica = string.Empty;
            else if (visualizador is VisualizacaoFuteboControl)
                ((VisualizacaoFuteboControl)visualizador).TituloMusica = string.Empty;
            if (visualizador.Parent != null && visualizador.Parent != this)
                visualizador.Parent.Controls.Remove(visualizador);

            pnlSpectrumHost.Controls.Add(visualizador);
            pnlSpectrumHost.Visible = true;
            visualizador.Dock = DockStyle.Fill;
            visualizador.Visible = true;
            pnlSpectrumHost.PerformLayout();
            RegistrarEstadoVisualizador(ObterNomeVisualizador(visualizador), visualizador);

            RestaurarJanelaPrincipalDepoisDaAppBar();
        }
        // --- Reuso da lÃƒÂ³gica FullScreen: ocultar/restaurar a janela principal ---
        private void OcultarJanelaPrincipalComoFullScreen()
        {
            if (!_janelaOcultadaPelaAppBar)
            {
                _estadoAnterior = this.WindowState;
            }
            this.WindowState = FormWindowState.Minimized;
        }

        private void RestaurarJanelaPrincipalComoFullScreen()
        {
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.WindowState = _estadoAnterior;
            }
            this.Show();
            this.Activate();
        }

        private void RestaurarJanelaPrincipalDepoisDaAppBar()
        {
            if (!_janelaOcultadaPelaAppBar) return;
            _janelaOcultadaPelaAppBar = false;
            RestaurarJanelaPrincipalComoFullScreen();
        }

        // Abre a VisualizaÃƒÂ§ÃƒÂ£o Full a partir da AppBar (duplo clique).
        // Indica se o Spectrum estÃƒÂ¡ hospedado na AppBar.
        private bool VisualizadorEstaNaAppBar()
        {
            Control visualizador = ObterVisualizadorAtivo();
            return _appBarVisualizer != null
                && !_appBarVisualizer.IsDisposed
                && visualizador != null
                && visualizador.Parent == _appBarVisualizer.VisualizerHost;
        }
        // Ao fechar o Full aberto pela AppBar, restaura apenas a AppBar.
        private void RetornarParaAppBarAposFull()
        {
            System.Diagnostics.Debug.WriteLine("[APPBAR] Retornando para AppBar");

            MoverVisualizerParaAppBar();

            if (_appBarVisualizer != null && !_appBarVisualizer.IsDisposed)
            {
                _appBarVisualizer.Show();
                _appBarVisualizer.Activate();
            }

            // A janela principal continua oculta (minimizada) enquanto a AppBar estiver ativa.
            OcultarJanelaPrincipalComoFullScreen();
        }

        // Atualiza o titulo desenhado pelo Spectrum (instancia unica: AppBar, Full ou Inicial).
        private void AtualizarAppBarStatus()
        {
            if (_appBarVisualizer == null || _appBarVisualizer.IsDisposed)
                return;

            Control visualizador = ObterVisualizadorAtivo();
            if (visualizador == null || visualizador.IsDisposed)
                return;

            string titulo = string.Empty;
            if (_player != null && _player.CurrentTrack != null)
            {
                Track track = _player.CurrentTrack;
                titulo = track.Title + " - " + track.BandName;
            }

            if (spectrum != null && !spectrum.IsDisposed)
                spectrum.TituloMusica = titulo;
            if (visualizacaoCordas != null && !visualizacaoCordas.IsDisposed)
                visualizacaoCordas.TituloMusica = titulo;
            if (visualizacaoOsciloscopio != null && !visualizacaoOsciloscopio.IsDisposed)
                visualizacaoOsciloscopio.TituloMusica = titulo;
            if (visualizacaoOsciloscopioTriplo != null && !visualizacaoOsciloscopioTriplo.IsDisposed)
                visualizacaoOsciloscopioTriplo.TituloMusica = titulo;
            if (visualizacaoAurora != null && !visualizacaoAurora.IsDisposed)
                visualizacaoAurora.TituloMusica = titulo;
            if (visualizacaoMargaridas != null && !visualizacaoMargaridas.IsDisposed)
                visualizacaoMargaridas.TituloMusica = titulo;
            if (visualizacaoCristais != null && !visualizacaoCristais.IsDisposed)
                visualizacaoCristais.TituloMusica = titulo;
            if (visualizacaoHomenzinhos != null && !visualizacaoHomenzinhos.IsDisposed)
                visualizacaoHomenzinhos.TituloMusica = titulo;
            if (visualizacaoDancarinos != null && !visualizacaoDancarinos.IsDisposed)
                visualizacaoDancarinos.TituloMusica = titulo;
            if (visualizacaoFutebo != null && !visualizacaoFutebo.IsDisposed)
                visualizacaoFutebo.TituloMusica = titulo;
        }
        private void BtnConfiguracaoLegado_Click(object sender, EventArgs e)
        {
            MessageBox.Show("Configurações ainda não implementadas.", "Configurações");
        }

        private void BtnConfiguracao_Click(object sender, EventArgs e)
        {
            using (var form = new ConfiguracoesForm(ObterConfiguracaoVisualizadores(), ObterConfiguracaoPadraoVisualizadores(), _iniService))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    RecarregarConfiguracaoVisualizadores();
                }
            }
        }

        private string ObterNomeAmigavelVisualizador(Type tipo)
        {
            if (tipo == null)
            {
                return "Visualização";
            }

            string nome = tipo.Name;
            return nome.StartsWith("Visualizer", StringComparison.Ordinal) ? nome.Substring("Visualizer".Length) : nome;
        }

        private List<VisualizerConfigItem> ObterConfiguracaoVisualizadores()
        {
            string ordemSalva = _iniService == null ? string.Empty : _iniService.Read("Visualizadores", "Ordem", string.Empty);
            string desabilitadosSalvos = _iniService == null ? string.Empty : _iniService.Read("Visualizadores", "Desabilitados", string.Empty);
            HashSet<string> desabilitados = new HashSet<string>(desabilitadosSalvos.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Type> tipos = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
            foreach (Type tipo in _visualizerTypes)
            {
                tipos[tipo.FullName] = tipo;
            }

            List<VisualizerConfigItem> resultado = new List<VisualizerConfigItem>();
            HashSet<string> adicionados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string[] ordem = ordemSalva.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string id in ordem)
            {
                Type tipo;
                if (tipos.TryGetValue(id, out tipo) && adicionados.Add(tipo.FullName))
                {
                    resultado.Add(new VisualizerConfigItem { Id = tipo.FullName, Nome = ObterNomeAmigavelVisualizador(tipo), Tipo = tipo, Enabled = !desabilitados.Contains(tipo.FullName) });
                }
            }

            foreach (Type tipo in _visualizerTypes)
            {
                if (adicionados.Add(tipo.FullName))
                {
                    resultado.Add(new VisualizerConfigItem { Id = tipo.FullName, Nome = ObterNomeAmigavelVisualizador(tipo), Tipo = tipo, Enabled = !desabilitados.Contains(tipo.FullName) });
                }
            }
            return resultado;
        }

        private List<VisualizerConfigItem> ObterConfiguracaoPadraoVisualizadores()
        {
            return _visualizerTypes.Select(tipo => new VisualizerConfigItem
            {
                Id = tipo.FullName,
                Nome = ObterNomeAmigavelVisualizador(tipo),
                Tipo = tipo,
                Enabled = true
            }).ToList();
        }

        private void AplicarConfiguracaoVisualizadores()
        {
            List<VisualizerConfigItem> itens = ObterConfiguracaoVisualizadores();
            _visualizerTypesAtivos = itens.Where(item => item.Enabled && item.Tipo != null).Select(item => item.Tipo).ToList();
            if (_visualizerTypesAtivos.Count == 0 && _visualizerTypes.Count > 0)
            {
                _visualizerTypesAtivos = new List<Type>(_visualizerTypes);
            }
            if (_currentVisualizerIndex >= _visualizerTypesAtivos.Count)
            {
                _currentVisualizerIndex = 0;
            }
        }

        private void RecarregarConfiguracaoVisualizadores()
        {
            Type tipoAtual = null;
            XP3.Visualizers.VisualizerBase visualizadorAberto = _visualizerWindow as XP3.Visualizers.VisualizerBase;
            if (visualizadorAberto != null && !visualizadorAberto.IsDisposed)
            {
                tipoAtual = visualizadorAberto.GetType();
            }
            else if (_visualizerTypesAtivos.Count > 0 && _currentVisualizerIndex >= 0 && _currentVisualizerIndex < _visualizerTypesAtivos.Count)
            {
                tipoAtual = _visualizerTypesAtivos[_currentVisualizerIndex];
            }

            AplicarConfiguracaoVisualizadores();
            int novoIndice = tipoAtual == null ? 0 : _visualizerTypesAtivos.IndexOf(tipoAtual);
            bool visualizadorAtualFoiDesabilitado = tipoAtual != null && novoIndice < 0;
            if (novoIndice < 0)
            {
                novoIndice = 0;
            }
            _currentVisualizerIndex = novoIndice;

            string ordem = string.Join(",", _visualizerTypesAtivos.Select(ObterNomeAmigavelVisualizador).ToArray());
            System.Diagnostics.Debug.WriteLine(
                $"[VISCFG] Configuração reaplicada. Ativos={_visualizerTypesAtivos.Count}");
            System.Diagnostics.Debug.WriteLine($"[VISCFG] Ordem={ordem}");

            if (visualizadorAtualFoiDesabilitado && _visualizerTypesAtivos.Count > 0)
            {
                // SÃƒÂ³ recria a janela quando o visualizador atual deixou de ser elegÃƒÂ­vel.
                AbrirVisualizador(_currentVisualizerIndex);
            }
        }

        private void BtnEqualizacao_Click(object sender, EventArgs e)
        {
            using (var form = new FrmEqualizacaoGeral(
                (bandas, ativa) =>
                {
                    _player.PreviewEqualizerBands(bandas, ativa);
                },
                () =>
                {
                    _player.RestaurarEqualizacaoDaTrackAtual();
                }))
            {
                if (form.ShowDialog(this) == DialogResult.OK)
                {
                    AtualizarVisualBotaoEqualizacao();
                    _player.RestaurarEqualizacaoDaTrackAtual();
                }
            }
        }

        private Rectangle ObterBoundsSubItemGrid(ListViewItem item, int coluna)
        {
            if (item == null || coluna < 0 || coluna >= lvTracks.Columns.Count)
                return Rectangle.Empty;

            Rectangle linha = item.Bounds;
            int x = linha.X;
            for (int i = 0; i < coluna; i++)
                x += lvTracks.Columns[i].Width;

            return new Rectangle(x, linha.Y, lvTracks.Columns[coluna].Width, linha.Height);
        }

        private void Renomear()
        {
            if (lvTracks.SelectedIndices.Count == 0) return;

            int index = lvTracks.SelectedIndices[0];
            var track = _allTracks[index];

            LogService.GravarInfo("Renomear UI", $"Tentando abrir editor para a música índice {index}: {track.Title}");

            // 1. Pega o retÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â¢ngulo (posiÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â§ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â£o) da cÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Â©lula
            ListViewItem item = lvTracks.Items[index];
            Rectangle rect = ObterBoundsSubItemGrid(item, COL_MUSICA);

            LogService.GravarInfo("Renomear UI", $"Coordenadas do TextBox -> X:{rect.X}, Y:{rect.Y}, Largura:{rect.Width}, Altura:{rect.Height}");

            // 2. Posiciona e exibe o TextBox
            txtEditorGrid.Bounds = rect;
            txtEditorGrid.Text = item.SubItems[COL_MUSICA].Text;
            txtEditorGrid.Tag = index;
            txtEditorGrid.Visible = true;
            txtEditorGrid.Focus();
            txtEditorGrid.SelectAll();
        }

        #endregion

        #region Eventos        

        private void button1_Click(object sender, EventArgs e)
        {
            XP3.Programacao frm = new XP3.Programacao();
            frm.ShowDialog();
            AtualizarIndicadorProximaProgramacao();
        }

        private void btnNext_Click(object sender, EventArgs e)
        {
             CancelarRetornoAEscolherAposScan();
            var trackAtual = _player.CurrentTrack;

            if (trackAtual != null)
            {
                IncrementarPularTrack(trackAtual);
            }

            _marcarMusicaAnteriorNaTroca = true;
            _player.Next();
        }

        private void AtualizarAEscolherAposScanner(IReadOnlyList<int> trackIdsInseridos, int? trackIdAtual)
        {
            if (InvokeRequired)
            {
                Invoke(new Action(() => AtualizarAEscolherAposScanner(trackIdsInseridos, trackIdAtual)));
                return;
            }

            try
            {
                int antes = _allTracks?.Count ?? 0;
                int? trackIdAntes = _player?.CurrentPlaybackTrackId;
                TimeSpan posicaoAntes = _player?.CurrentTime ?? TimeSpan.Zero;
                int playlistIdAEscolher = _trackRepo.GetAllPlaylists()
                    .Where(playlist => playlist != null && EhPlaylistAEscolher(playlist.Name))
                    .Select(playlist => playlist.Id)
                    .FirstOrDefault();
                int[] idsNotificados = (trackIdsInseridos ?? Array.Empty<int>()).Where(id => id > 0).Distinct().ToArray();

                LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=NotificacaoRecebida PlaylistAtualId={_currentPlaylistId} PlaylistAEscolherId={playlistIdAEscolher} NovosNotificados={idsNotificados.Length} TrackIdAntes={trackIdAntes?.ToString() ?? "null"}");
                if (playlistIdAEscolher <= 0 || _currentPlaylistId != playlistIdAEscolher)
                {
                    LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=Falha Etapa=ValidarPlaylist Motivo=PlaylistAEscolherNaoEstaAtiva PlaylistAtualId={_currentPlaylistId} PlaylistAEscolherId={playlistIdAEscolher}");
                    return;
                }

                List<Track> tracksNoBanco = _trackRepo.GetTracksByPlaylist(playlistIdAEscolher)
                    .Where(track => track != null)
                    .ToList();
                LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=ConsultaAEscolher DatabasePath={AppConfig.DatabasePath} ListaId={playlistIdAEscolher} Notificados={idsNotificados.Length} QuantidadeBanco={_trackRepo.GetTrackIdsByPlaylist(playlistIdAEscolher).Count} QuantidadeRetornada={tracksNoBanco.Count}");

                if (_allTracks == null)
                    _allTracks = new List<Track>();
                var idsVisiveisNovos = new List<int>();
                foreach (Track trackBanco in tracksNoBanco)
                {
                    int indiceExistente = _allTracks.FindIndex(track => track != null && track.Id == trackBanco.Id);
                    if (indiceExistente < 0)
                    {
                        _allTracks.Add(trackBanco);
                        idsVisiveisNovos.Add(trackBanco.Id);
                        continue;
                    }

                    Track trackEmMemoria = _allTracks[indiceExistente];
                    bool mesmoArquivo = string.Equals(trackEmMemoria.FilePath, trackBanco.FilePath, StringComparison.OrdinalIgnoreCase);
                    if (!mesmoArquivo && trackBanco.Id != trackIdAtual)
                    {
                        _allTracks[indiceExistente] = trackBanco;
                        idsVisiveisNovos.Add(trackBanco.Id);
                        LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=TrackIdReconciliado TrackId={trackBanco.Id} Motivo=CaminhoPersistidoDiferente");
                    }
                }

                int? trackIdDepois = _player?.CurrentPlaybackTrackId;
                TimeSpan posicaoDepois = _player?.CurrentTime ?? TimeSpan.Zero;
                bool faixaAtualPreservada = _player != null
                    && _player.AtualizarPlaylistPreservandoTrackAtual(_allTracks, trackIdAtual);
                if (_player != null)
                    _player.AplicarRegraPularPulado = true;

                SincronizarVirtualListSize("ScannerAEscolherAppend");
                if (lvTracks != null && !lvTracks.IsDisposed)
                {
                    lvTracks.Invalidate();
                    lvTracks.Refresh();
                    int indiceAtual = trackIdAtual.HasValue
                        ? _allTracks.FindIndex(track => track != null && track.Id == trackIdAtual.Value)
                        : -1;
                    if (indiceAtual >= 0 && indiceAtual < lvTracks.VirtualListSize)
                    {
                        lvTracks.Items[indiceAtual].Selected = true;
                        lvTracks.EnsureVisible(indiceAtual);
                    }
                }
                if (lblTrackCount != null)
                    lblTrackCount.Text = $"{_allTracks.Count} músicas encontradas";

                bool posicaoPreservada = trackIdAntes.HasValue
                    && trackIdDepois == trackIdAntes
                    && Math.Abs((posicaoDepois - posicaoAntes).TotalMilliseconds) < 100;
                LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=AtualizacaoGrade QuantidadeAntes={antes} QuantidadeDepois={_allTracks.Count} NovosTrackIdsVisiveis={string.Join(",", idsVisiveisNovos)}");
                LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=EstadoReproducao TrackIdAntes={trackIdAntes?.ToString() ?? "null"} TrackIdDepois={trackIdDepois?.ToString() ?? "null"} PosicaoPreservada={posicaoPreservada} AtualizacaoIndicePreservouTrack={faixaAtualPreservada}");
                LogService.GravarEventoDiagnostico($"[SCANNER-IMPORTACAO] Evento=AtualizacaoAEscolher TrackIdsRecebidos={idsNotificados.Length} Adicionadas={idsVisiveisNovos.Count} TotalExibido={_allTracks.Count} Resultado={(idsVisiveisNovos.Count > 0 ? "SUCESSO" : "SEM_NOVOS_NA_INTERFACE")}");
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=Falha Etapa=AtualizarAEscolher Motivo={ex.GetType().Name}:{ex.Message}");
                throw;
            }
        }

        private void btnScan_Click_1(object sender, EventArgs e)
        {
            var frm = new XP3.Forms.ScannerForm();
            DialogResult resultadoScanner = frm.ShowDialog();
            int novasMusicas = frm.UltimasMusicasInseridas;
            int associadasAEscolher = frm.UltimasMusicasAssociadasAEscolher;
            IReadOnlyList<int> trackIdsInseridos = frm.UltimosTrackIdsInseridos;
            bool houvePersistencia = novasMusicas > 0 || associadasAEscolher > 0
                || (trackIdsInseridos != null && trackIdsInseridos.Count > 0);
            LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=ScannerConcluido DialogResult={resultadoScanner} Novas={novasMusicas} Associadas={associadasAEscolher} TrackIds={trackIdsInseridos?.Count ?? 0} DatabasePath={AppConfig.DatabasePath}");
            if (resultadoScanner != DialogResult.OK && !houvePersistencia)
            {
                LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=NotificacaoIgnorada Motivo=DialogoCanceladoSemPersistencia DialogResult={resultadoScanner}");
                return;
            }

            try
            {
                if (novasMusicas > 0 && trackIdsInseridos != null)
                    RegistrarImportacaoNoCicloAvaliacao(trackIdsInseridos);

                int playlistIdAntesDoScan = _currentPlaylistId;
                bool listaAtualAEscolher = ListaAtualEhAEscolher();
                bool estavaTocando = _player.IsPlaying;
                var musicaTocandoAgora = _player.CurrentTrack;
                int? trackIdAtual = _player.CurrentPlaybackTrackId ?? musicaTocandoAgora?.Id;

                if (listaAtualAEscolher)
                {
                    LogService.GravarEventoDiagnostico($"[SCANNER-ATUALIZACAO-UI] Evento=AtualizacaoSolicitada PlaylistAtualId={_currentPlaylistId} TrackIdAtual={trackIdAtual?.ToString() ?? "null"} Origem={(resultadoScanner == DialogResult.OK ? "DialogoOK" : "ImportacaoPersistida")}");
                    AtualizarAEscolherAposScanner(trackIdsInseridos, trackIdAtual);
                    return;
                }

                // Fora da AEscolher, preserva integralmente o fluxo das etapas 38C/38D.
                LoadPlaylist(playlistIdAntesDoScan, musicaTocandoAgora == null);

                if (frm.UltimasMusicasInseridas > 0 && estavaTocando && musicaTocandoAgora != null)
                {
                    int idAEscolher = _trackRepo.GetOrCreatePlaylist("AEscolher");
                    _retornoAEscolherAposScanPendente = true;
                    _trackIdRetornoAEscolherAposScan = musicaTocandoAgora.Id;
                    Debug.WriteLine("[SCAN FLOW] Retorno AEscolher pendente; inseridas=" + frm.UltimasMusicasInseridas + " trackId=" + musicaTocandoAgora.Id + " lista=" + idAEscolher);
                    MostrarAvisoScanner();
                }

                if (musicaTocandoAgora != null)
                {
                    int novoIndice = _allTracks.FindIndex(track => track != null && track.Id == musicaTocandoAgora.Id);
                    if (novoIndice >= 0)
                    {
                        _player.AtualizarIndiceAposRemocao(novoIndice);
                        lvTracks.Items[novoIndice].Selected = true;
                        GarantirMusicaVisivelNaGrid(novoIndice);
                    }
                    else
                    {
                        Debug.WriteLine($"[SCAN FLOW] Faixa atual nao encontrada apos recarga; playback preservado trackId={musicaTocandoAgora.Id}");
                    }
                }
                else if (lvTracks.Items.Count > 0 && !estavaTocando)
                {
                    _player.PlayAutomatico(0);
                }
            }
            catch (Exception ex)
            {
                LogService.GravarErro("btnScan_Click_1", ex);
            }
        }
        private void CancelarRetornoAEscolherAposScan()
         {
             _retornoAEscolherAposScanPendente = false;
             _trackIdRetornoAEscolherAposScan = null;
         }

        private void InicializarAvisoScanner()
        {
            _pnlAvisoScanner = new Panel
            {
                Name = "pnlAvisoScanner",
                BackColor = pnlControls.BackColor,
                Visible = false,
                TabStop = false
            };

            _lblAvisoScanner = new Label
            {
                Name = "lblAvisoScanner",
                ForeColor = Color.White,
                Text = "Novas músicas foram adicionadas.\r\nIr para AEscolher agora?",
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };

            _btnScannerAEscolherSim = CriarBotaoAvisoScanner("Sim");
            _btnScannerAEscolherNao = CriarBotaoAvisoScanner("Não");
            _btnScannerAEscolherSim.Click += (s, e) => IrParaAEscolherAgoraAposScanner();
            _btnScannerAEscolherNao.Click += (s, e) => OcultarAvisoScanner();

            _pnlAvisoScanner.Controls.Add(_lblAvisoScanner);
            _pnlAvisoScanner.Controls.Add(_btnScannerAEscolherSim);
            _pnlAvisoScanner.Controls.Add(_btnScannerAEscolherNao);
            pnlControls.Controls.Add(_pnlAvisoScanner);

            _timerAvisoScanner = new System.Windows.Forms.Timer { Interval = 10000 };
            _timerAvisoScanner.Tick += (s, e) => OcultarAvisoScanner();
        }

        private Button CriarBotaoAvisoScanner(string texto)
        {
            return new Button
            {
                Text = texto,
                Size = new Size(55, 26),
                BackColor = Color.FromArgb(60, 60, 60),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                UseVisualStyleBackColor = false,
                TabStop = true
            };
        }

        private void MostrarAvisoScanner()
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                BeginInvoke(new Action(MostrarAvisoScanner));
                return;
            }

            AjustarLayoutControlesInferiores();
            _timerAvisoScanner.Stop();
            _pnlAvisoScanner.Visible = true;
            _pnlAvisoScanner.BringToFront();
            _timerAvisoScanner.Start();
        }

        private void OcultarAvisoScanner()
        {
            if (IsDisposed || Disposing)
                return;

            if (InvokeRequired)
            {
                BeginInvoke(new Action(OcultarAvisoScanner));
                return;
            }

            _timerAvisoScanner?.Stop();
            if (_pnlAvisoScanner != null && !_pnlAvisoScanner.IsDisposed)
                _pnlAvisoScanner.Visible = false;
        }

        private void InicializarAvisoAEscolher30s()
        {
            _timerAvisoAEscolher30s = new System.Windows.Forms.Timer { Interval = 200 };
            _timerAvisoAEscolher30s.Tick += TimerAvisoAEscolher30s_Tick;
            _timerAvisoAEscolher30s.Start();
        }

        private void InicializarTrayIconXp3()
        {
            if (_trayIconXp3 != null)
                return;

            _trayIconXp3 = new NotifyIcon
            {
                Icon = Icon ?? SystemIcons.Application,
                Text = "XP3",
                Visible = true
            };
        }

        private Point ObterPosicaoBalaoTray(Size tamanho)
        {
            Screen tela = null;
            try
            {
                if (IsHandleCreated && Handle != IntPtr.Zero)
                    tela = Screen.FromHandle(Handle);
            }
            catch
            {
                tela = null;
            }

            tela = tela ?? Screen.PrimaryScreen;
            Rectangle area = tela == null ? Screen.PrimaryScreen.WorkingArea : tela.WorkingArea;
            const int margem = 12;
            int x = Math.Max(area.Left, area.Right - tamanho.Width - margem);
            int y = Math.Max(area.Top, area.Bottom - tamanho.Height - margem);
            return new Point(x, y);
        }

        private bool ListaVisualAtualEhAEscolher()
        {
            if (_listaTemporariaPaisAtiva)
                return false;

            if (_currentPlaylistId <= 0 || _player == null || _player.CurrentPlaylistId != _currentPlaylistId)
                return false;

            if (_playlistAEscolherParId > 0 && _currentPlaylistId == _playlistAEscolherParId)
                return true;

            if (_playlistIdVerificadaAvisoAEscolher != _currentPlaylistId)
            {
                _playlistIdVerificadaAvisoAEscolher = _currentPlaylistId;
                try
                {
                    string nome = _trackRepo?.GetPlaylistName(_currentPlaylistId);
                    _playlistVerificadaEhAEscolherAviso = string.Equals(
                        nome?.Trim(), "AESCOLHER", StringComparison.OrdinalIgnoreCase);
                }
                catch (Exception ex)
                {
                    _playlistVerificadaEhAEscolherAviso = false;
                    LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=Falha Etapa=IdentificarPlaylist Motivo={ex.GetType().Name}");
                }
            }

            return _playlistVerificadaEhAEscolherAviso;
        }

        private void TimerAvisoAEscolher30s_Tick(object sender, EventArgs e)
        {
            if (IsDisposed || Disposing)
                return;

            AtualizarEscutasAEscolher();
            if (!_startupPlaylistResolvido || _avisoAEscolher30sSuspenso)
                return;

            int? trackId = _player?.CurrentPlaybackTrackId;
            long geracao = _player?.PlaybackGeneration ?? -1;
            if (trackId.HasValue && trackId.Value > 0)
                SincronizarContextoAvisoAEscolher30s(_player?.CurrentTrack, "TICK");
            bool mesmoContexto = ListaVisualAtualEhAEscolher()
                && trackId.HasValue
                && trackId.Value > 0
                && (_player.IsPlaying || _player.IsPaused);

            if (_trackIdAvisoAEscolher30s.HasValue
                && (!mesmoContexto || trackId != _trackIdAvisoAEscolher30s || geracao != _geracaoAvisoAEscolher30s))
            {
                string motivoCancelamento = !ListaVisualAtualEhAEscolher()
                    ? "TROCA_CONTEXTO"
                    : trackId != _trackIdAvisoAEscolher30s || geracao != _geracaoAvisoAEscolher30s
                        ? "TROCA_FAIXA"
                        : "PLAYER_STOPPED";
                CancelarAvisoAEscolher30s(motivoCancelamento);
            }

            if (!mesmoContexto)
            {
                _segundosEfetivosAvisoAEscolher30s = 0;
                _trackIdAvisoAEscolher30s = null;
                _geracaoAvisoAEscolher30s = -1;
                return;
            }

            if (!VerificarElegibilidadeAviso30s(trackId.Value, geracao, false, "TICK"))
            {
                bool musicaEscolhida = _trackIdElegibilidadeAviso30s == trackId.Value
                    && _geracaoElegibilidadeAviso30s == geracao
                    && !_avisoPermitidoTrackAtual;
                bool avisoDaFaixa = _trackIdAvisoAEscolher30s == trackId
                    || _contextoJanelaAvisoAEscolher30s?.TrackId == trackId;
                if (avisoDaFaixa)
                    CancelarAvisoAEscolher30s(musicaEscolhida ? "MUSICA_ESCOLHIDA" : "ELEGIBILIDADE_INDETERMINADA");
                _segundosEfetivosAvisoAEscolher30s = 0;
                _trackIdAvisoAEscolher30s = null;
                _geracaoAvisoAEscolher30s = -1;
                return;
            }

            if (!_trackIdAvisoAEscolher30s.HasValue)
            {
                _trackIdAvisoAEscolher30s = trackId;
                _geracaoAvisoAEscolher30s = geracao;
                _segundosEfetivosAvisoAEscolher30s = 0;
                _ultimoTickAvisoAEscolher30s = Stopwatch.GetTimestamp();
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=ContagemIniciada TrackId={trackId} Geracao={geracao} PlaylistId={_currentPlaylistId} Motivo=AINDA_NAO_ESCOLHIDA");
            }

            long agora = Stopwatch.GetTimestamp();
            double delta = _ultimoTickAvisoAEscolher30s == 0
                ? 0
                : (agora - _ultimoTickAvisoAEscolher30s) / (double)Stopwatch.Frequency;
            _ultimoTickAvisoAEscolher30s = agora;

            if (_formAvisoAEscolher30s != null && !_formAvisoAEscolher30s.IsDisposed && _formAvisoAEscolher30s.Visible)
                return;

            if (!_player.IsPlaying)
                return;

            // Um atraso da UI não equivale a áudio ouvido durante todo o intervalo.
            _segundosEfetivosAvisoAEscolher30s += Math.Max(0, Math.Min(delta, 0.5));
            if (_segundosEfetivosAvisoAEscolher30s >= 30)
            {
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=IntervaloCompleto TrackId={trackId} SegundosEfetivos={_segundosEfetivosAvisoAEscolher30s:0.0}");
                ExibirAvisoAEscolher30s(trackId.Value, geracao);
            }
        }

        private void AtualizarEscutasAEscolher()
        {
            if (IsDisposed || Disposing || InvokeRequired)
                return;

            int? trackId = _player?.CurrentPlaybackTrackId;
            Track track = _player?.CurrentTrack;
            long geracao = _player?.PlaybackGeneration ?? -1;
            bool reproduzindoFaixaDaAEscolher = _startupPlaylistResolvido
                && ListaVisualAtualEhAEscolher()
                && _player?.IsPlaying == true
                && trackId.HasValue
                && trackId.Value > 0
                && track != null
                && track.Id == trackId.Value;

            if (!reproduzindoFaixaDaAEscolher)
            {
                _trackIdEmProgressoEscutada = -1;
                _geracaoEmProgressoEscutada = -1;
                _ultimaPosicaoEscutadaMs = 0;
                _ultimoTickProgressoEscutada = 0;
                _progressoEfetivoEscutadaMs = 0;
                AtualizarIndicadoresAvaliacaoAEscolher(true);
                return;
            }

            long posicaoAtualMs = Math.Max(0, (long)_player.CurrentTime.TotalMilliseconds);
            long tickAtual = Stopwatch.GetTimestamp();
            if (_trackIdEmProgressoEscutada != trackId.Value || _geracaoEmProgressoEscutada != geracao)
            {
                _trackIdEmProgressoEscutada = trackId.Value;
                _geracaoEmProgressoEscutada = geracao;
                _ultimaPosicaoEscutadaMs = posicaoAtualMs;
                _ultimoTickProgressoEscutada = tickAtual;
                _progressoEfetivoEscutadaMs = 0;
                AtualizarIndicadoresAvaliacaoAEscolher(true);
                return;
            }

            double intervaloMs = _ultimoTickProgressoEscutada == 0
                ? 0
                : (tickAtual - _ultimoTickProgressoEscutada) * 1000d / Stopwatch.Frequency;
            long deltaAudioMs = posicaoAtualMs - _ultimaPosicaoEscutadaMs;
            _ultimaPosicaoEscutadaMs = posicaoAtualMs;
            _ultimoTickProgressoEscutada = tickAtual;

            double maximoDeltaNaturalMs = Math.Max(500d, intervaloMs * 2d + 100d);
            if (deltaAudioMs > 0 && deltaAudioMs <= maximoDeltaNaturalMs)
                _progressoEfetivoEscutadaMs += Math.Min(deltaAudioMs, maximoDeltaNaturalMs);

            if (_progressoEfetivoEscutadaMs >= 1000d)
            {
                if (_roundStoreAEscolherCorrompido)
                {
                    LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado TrackId=" + trackId.Value + " Motivo=ESTADO_V2_INVALIDO Operacao=ESCUTA");
                    _progressoEfetivoEscutadaMs = 0;
                    AtualizarIndicadoresAvaliacaoAEscolher(true);
                    return;
                }
                var rodadaAtiva = ObterRodadaAtivaAEscolher();
                if (rodadaAtiva != null)
                {
                    var participante = ObterParticipanteRodada(trackId.Value, "ESCUTA");
                    if (participante != null)
                    {
                        bool novaEscuta = _roundStoreAEscolher.RegisterListening(_roundStateAEscolher, rodadaAtiva.RoundId, participante.ParticipantId);
                        bool persistiu = !novaEscuta || SalvarRodadasAvaliacaoAEscolher(rodadaAtiva.RoundId);
                        LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=Escuta RodadaId=" + rodadaAtiva.RoundId
                            + " TrackId=" + trackId.Value + " Resultado=" + (persistiu ? (novaEscuta ? "REGISTRADA" : "JA_REGISTRADA") : "FALHA_PERSISTENCIA"));
                    }
                }
                else
                {
                    if (_trackIdSemRodadaEscutaLogado != trackId.Value
                        || _geracaoSemRodadaEscutaLogada != geracao)
                    {
                        _trackIdSemRodadaEscutaLogado = trackId.Value;
                        _geracaoSemRodadaEscutaLogada = geracao;
                        LogService.GravarEventoDiagnostico("[AE-RODADA] Evento=EventoIgnorado TrackId=" + trackId.Value + " Geracao=" + geracao + " Motivo=SEM_RODADA_ATIVA Operacao=ESCUTA");
                    }
                }

                _progressoEfetivoEscutadaMs = 0;
            }

            AtualizarIndicadoresAvaliacaoAEscolher(true);
        }

        private static string CriarIdentidadeEscutada(Track track)
        {
            if (track == null) return null;
            string identidade;
            if (!string.IsNullOrWhiteSpace(track.FilePath))
            {
                try
                {
                    identidade = "PATH|" + Path.GetFullPath(track.FilePath).Trim().ToUpperInvariant();
                }
                catch
                {
                    identidade = "PATH|" + track.FilePath.Trim().ToUpperInvariant();
                }
            }
            else
            {
                identidade = "TRACK|" + track.Id + "|" + track.BandId + "|"
                    + (track.Title ?? string.Empty).Trim().ToUpperInvariant();
            }

            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identidade)))
                    .Replace("-", string.Empty);
        }

        private void RegistrarLogEscutada(string evento, string detalhes)
        {
            LogService.GravarEventoDiagnostico("[AE-ESCUTADAS] Evento=" + evento + " " + detalhes);
        }

        private bool VerificarElegibilidadeAviso30s(int trackId, long geracao, bool forcarConsulta = false, string origem = "TICK")
        {
            if (!forcarConsulta
                && _trackIdElegibilidadeAviso30s == trackId
                && _geracaoElegibilidadeAviso30s == geracao)
                return _avisoPermitidoTrackAtual;

            try
            {
                int playlistAEscolherId = ObterPlaylistAEscolherIdPersistida();
                if (playlistAEscolherId <= 0)
                    throw new InvalidOperationException("Playlist AEscolher não identificada.");
                List<Playlist> playlistsNormais = _trackRepo.GetPlaylistsNormaisByMusicaId(trackId, playlistAEscolherId);
                bool possuiPlaylistNormal = playlistsNormais.Count > 0;
                DefinirElegibilidadeAviso30s(trackId, geracao, !possuiPlaylistNormal);
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=ConsultaElegibilidade TrackId={trackId} Geracao={geracao} PlaylistsNormais={playlistsNormais.Count} Escolhida={possuiPlaylistNormal} AvisoPermitido={!possuiPlaylistNormal} Origem={origem}");
                if (possuiPlaylistNormal)
                    LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=AvisoSuprimido TrackId={trackId} Motivo=JA_ESCOLHIDA");
                return !possuiPlaylistNormal;
            }
            catch (Exception ex)
            {
                DefinirElegibilidadeAviso30s(trackId, geracao, false);
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=VerificarElegibilidade TrackId={trackId} PossuiPlaylistNormal=INDETERMINADO AvisoPermitido=False");
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=Falha Etapa=VerificarElegibilidade TrackId={trackId} Motivo={ex.GetType().Name}:{ex.Message}");
                return false;
            }
        }

        private bool AtualizarElegibilidadeAviso30sParaFaixaAtual(string origem)
        {
            int? trackId = _player?.CurrentPlaybackTrackId;
            long geracao = _player?.PlaybackGeneration ?? -1;
            if (!trackId.HasValue || trackId.Value <= 0 || !ListaVisualAtualEhAEscolher())
                return false;

            bool permitida = VerificarElegibilidadeAviso30s(trackId.Value, geracao, true, origem);
            if (!permitida)
            {
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=InicioContagemBloqueado TrackId={trackId.Value} Motivo=MUSICA_JA_ESCOLHIDA Origem={origem}");
                CancelarAvisoAEscolher30s("MUSICA_ESCOLHIDA");
            }
            return permitida;
        }

        private void ExibirAvisoAEscolher30s(int trackId, long geracao)
        {
            if (IsDisposed || Disposing || _trackIdAvisoAEscolher30s != trackId || _geracaoAvisoAEscolher30s != geracao)
                return;

            if (!ListaVisualAtualEhAEscolher()
                || _player?.CurrentPlaybackTrackId != trackId
                || _player?.PlaybackGeneration != geracao
                || _player?.CurrentTrack == null
                || _player.CurrentTrack.Id != trackId
                || _player.IsPlaying != true)
            {
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=AvisoBloqueado TrackId={trackId} Geracao={geracao} Motivo=CONTEXTO_REPRODUCAO_INVALIDO");
                CancelarAvisoAEscolher30s("CONTEXTO_INVALIDO");
                return;
            }

            LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=TentativaExibirAviso TrackId={trackId} Escolhida=CONSULTAR Geracao={geracao} AvisoId={_proximoIdAvisoAEscolher30s + 1}");
            if (!VerificarElegibilidadeAviso30s(trackId, geracao, true, "ANTES_EXIBIR"))
            {
                CancelarAvisoAEscolher30s("MUSICA_ESCOLHIDA");
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=AvisoSuprimido TrackId={trackId} Motivo=MUSICA_ESCOLHIDA");
                return;
            }

            if (_formAvisoAEscolher30s != null && !_formAvisoAEscolher30s.IsDisposed && _formAvisoAEscolher30s.Visible)
                return;

            FormWindowState windowStateAntes = WindowState;
            string estadoJanelaPrincipal = windowStateAntes == FormWindowState.Minimized
                ? "MINIMIZADA"
                : "RESTAURADA";
            long avisoId = ++_proximoIdAvisoAEscolher30s;
            _contextoJanelaAvisoAEscolher30s = new ContextoJanelaAvisoAEscolher30s
            {
                AvisoId = avisoId,
                TrackId = trackId,
                GeracaoReproducao = geracao,
                WindowStateAntes = windowStateAntes
            };
            LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=MostrarBalao TrackId={trackId} AvisoId={avisoId} JanelaPrincipal={estadoJanelaPrincipal}");

            if (_formAvisoAEscolher30s == null || _formAvisoAEscolher30s.IsDisposed)
                CriarFormularioAvisoAEscolher30s();

            VincularRespostasMouseAviso(avisoId);

            Track track = _allTracks?.FirstOrDefault(item => item != null && item.Id == trackId);
            string titulo = string.IsNullOrWhiteSpace(track?.Title) ? "" : "\r\n" + track.Title;
            _lblAvisoAEscolher30s.Text = "Apagar a música?" + titulo;
            _formAvisoAEscolher30s.StartPosition = FormStartPosition.Manual;
            _formAvisoAEscolher30s.Location = ObterPosicaoBalaoTray(_formAvisoAEscolher30s.Size);
            _formAvisoAEscolher30s.TopMost = true;
            Rectangle areaUtil = Screen.FromPoint(_formAvisoAEscolher30s.Location).WorkingArea;
            LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=ExibicaoSolicitada AvisoId={avisoId}");
            LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=EstadoJanela AvisoId={avisoId} VisibleAntes={_formAvisoAEscolher30s.Visible} IsDisposed={_formAvisoAEscolher30s.IsDisposed} Bounds={_formAvisoAEscolher30s.Bounds} WorkingArea={areaUtil} JanelaPrincipalMinimizada={WindowState == FormWindowState.Minimized}");
            _formAvisoAEscolher30s.Show();
            bool exibido = !_formAvisoAEscolher30s.IsDisposed && _formAvisoAEscolher30s.Visible;
            if (!exibido)
            {
                LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=FalhaExibicao Motivo=FormularioNaoVisivel AvisoId={avisoId}");
                CancelarAvisoAEscolher30s("FALHA_EXIBICAO");
                return;
            }
            LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=EstadoJanela AvisoId={avisoId} Visible={_formAvisoAEscolher30s.Visible} IsDisposed={_formAvisoAEscolher30s.IsDisposed} Bounds={_formAvisoAEscolher30s.Bounds} WorkingArea={areaUtil} JanelaPrincipalMinimizada={WindowState == FormWindowState.Minimized}");
            LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=ExibidoSemAtivacao AvisoId={avisoId} JanelaPrincipalAlterada={(WindowState != windowStateAntes)}");
            LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=Exibido TrackId={trackId} AvisoId={avisoId}");
        }

        private void VincularRespostasMouseAviso(long avisoId)
        {
            if (_handlerMouseSimAviso30s != null)
                _btnAvisoAEscolherSim.MouseClick -= _handlerMouseSimAviso30s;
            if (_handlerMouseMais30Aviso30s != null)
                _btnAvisoAEscolherMais30.MouseClick -= _handlerMouseMais30Aviso30s;

            _handlerMouseSimAviso30s = (sender, args) =>
            {
                if (args.Button == MouseButtons.Left)
                    ConfirmarApagarMusicaAvisada(avisoId);
            };
            _handlerMouseMais30Aviso30s = (sender, args) =>
            {
                if (args.Button == MouseButtons.Left)
                    AdiarAvisoAEscolher30s(avisoId);
            };
            _btnAvisoAEscolherSim.MouseClick += _handlerMouseSimAviso30s;
            _btnAvisoAEscolherMais30.MouseClick += _handlerMouseMais30Aviso30s;
        }

        private void CriarFormularioAvisoAEscolher30s()
        {
            _formAvisoAEscolher30s = new FormAvisoMouseOnly
            {
                Text = "XP3 — Avaliação da música",
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.CenterParent,
                ShowInTaskbar = false,
                TopMost = true,
                KeyPreview = true,
                ClientSize = new Size(340, 112),
                BackColor = Color.FromArgb(45, 45, 48)
            };
            _formAvisoAEscolher30s.AcceptButton = null;
            _formAvisoAEscolher30s.CancelButton = null;
            _lblAvisoAEscolher30s = new Label
            {
                AutoEllipsis = true,
                ForeColor = Color.White,
                Location = new Point(12, 10),
                Size = new Size(316, 48),
                Text = "Apagar a música?",
                TextAlign = ContentAlignment.MiddleLeft
            };
            _btnAvisoAEscolherSim = CriarBotaoAvisoScanner("Sim");
            _btnAvisoAEscolherSim.Size = new Size(80, 30);
            _btnAvisoAEscolherSim.Location = new Point(158, 70);
            ConfigurarBotaoMouseOnly(_btnAvisoAEscolherSim);
            _btnAvisoAEscolherMais30 = CriarBotaoAvisoScanner("Mais 30s");
            _btnAvisoAEscolherMais30.Size = new Size(90, 30);
            _btnAvisoAEscolherMais30.Location = new Point(244, 70);
            ConfigurarBotaoMouseOnly(_btnAvisoAEscolherMais30);
            _formAvisoAEscolher30s.Controls.Add(_lblAvisoAEscolher30s);
            _formAvisoAEscolher30s.Controls.Add(_btnAvisoAEscolherSim);
            _formAvisoAEscolher30s.Controls.Add(_btnAvisoAEscolherMais30);
            _formAvisoAEscolher30s.FormClosing += (s, e) =>
            {
                if (!_processandoSimAvisoAEscolher30s)
                    CancelarAvisoAEscolher30s("FECHAMENTO_AVISO");
            };
        }

        private static void ConfigurarBotaoMouseOnly(Button button)
        {
            button.TabStop = false;
            button.UseMnemonic = false;
            button.DialogResult = DialogResult.None;
        }

        private void AdiarAvisoAEscolher30s(long avisoId)
        {
            ContextoJanelaAvisoAEscolher30s contexto = _contextoJanelaAvisoAEscolher30s;
            if (_processandoRespostaAvisoAEscolher30s || contexto == null || contexto.AvisoId != avisoId)
                return;
            int? trackId = _trackIdAvisoAEscolher30s;
            long geracao = _geracaoAvisoAEscolher30s;
            if (!trackId.HasValue
                || contexto.TrackId != trackId.Value
                || contexto.GeracaoReproducao != geracao
                || _player?.CurrentPlaybackTrackId != trackId
                || _player.PlaybackGeneration != geracao
                || !ListaVisualAtualEhAEscolher())
            {
                CancelarAvisoAEscolher30s("TROCA_FAIXA");
                return;
            }

            _processandoRespostaAvisoAEscolher30s = true;
            try
            {
                EsconderFormularioAvisoAEscolher30s();
                _segundosEfetivosAvisoAEscolher30s = 0;
                _ultimoTickAvisoAEscolher30s = Stopwatch.GetTimestamp();
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=Resposta Opcao=MAIS_30S Origem=MOUSE AvisoId={avisoId} TrackId={trackId} NovaContagem=True");
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=NovaContagem30s TrackId={trackId} Geracao={geracao} AvisoId={avisoId}");
                if (ReferenceEquals(_contextoJanelaAvisoAEscolher30s, contexto))
                    _contextoJanelaAvisoAEscolher30s = null;
            }
            finally
            {
                _processandoRespostaAvisoAEscolher30s = false;
            }
        }

        private void SincronizarContextoAvisoAEscolher30s(Track track, string origem)
        {
            int? trackIdAtual = _player?.CurrentPlaybackTrackId;
            long geracaoAtual = _player?.PlaybackGeneration ?? -1;
            if (!trackIdAtual.HasValue || trackIdAtual.Value <= 0 || geracaoAtual < 0)
                return;
            if (track != null && track.Id != trackIdAtual.Value)
                return;

            if (_trackIdContextoAvisoAEscolher30s == trackIdAtual.Value
                && _geracaoContextoAvisoAEscolher30s == geracaoAtual)
                return;

            int trackAnterior = _trackIdContextoAvisoAEscolher30s;
            long geracaoAnterior = _geracaoContextoAvisoAEscolher30s;
            _trackIdContextoAvisoAEscolher30s = trackIdAtual.Value;
            _geracaoContextoAvisoAEscolher30s = geracaoAtual;
            _trackIdSemRodadaEscutaLogado = -1;
            _geracaoSemRodadaEscutaLogada = -1;

            bool avisoAntigoPertenceAoContextoAnterior = _trackIdAvisoAEscolher30s.HasValue
                && (_trackIdAvisoAEscolher30s.Value != trackIdAtual.Value
                    || _geracaoAvisoAEscolher30s != geracaoAtual);
            if (avisoAntigoPertenceAoContextoAnterior)
                CancelarAvisoAEscolher30s("TROCA_FAIXA");
            else
            {
                _segundosEfetivosAvisoAEscolher30s = 0;
                _trackIdAvisoAEscolher30s = null;
                _geracaoAvisoAEscolher30s = -1;
                _contextoJanelaAvisoAEscolher30s = null;
                _ultimoTickAvisoAEscolher30s = Stopwatch.GetTimestamp();
            }

            _trackIdElegibilidadeAviso30s = -1;
            _geracaoElegibilidadeAviso30s = -1;
            _avisoPermitidoTrackAtual = false;
            LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=NovaFaixa TrackId={trackIdAtual.Value} Geracao={geracaoAtual} PlaylistId={_currentPlaylistId} Origem={origem} TrackAnteriorId={(trackAnterior > 0 ? trackAnterior.ToString() : "null")} GeracaoAnterior={geracaoAnterior}");
        }

        private void EsconderFormularioAvisoAEscolher30s()
        {
            if (_formAvisoAEscolher30s != null && !_formAvisoAEscolher30s.IsDisposed)
            {
                _formAvisoAEscolher30s.TopMost = false;
                _formAvisoAEscolher30s.Hide();
            }
        }

        private void CancelarAvisoAEscolher30s(string motivo)
        {
            int? trackId = _trackIdAvisoAEscolher30s;
            bool haviaAviso = trackId.HasValue || (_formAvisoAEscolher30s != null && _formAvisoAEscolher30s.Visible);
            EsconderFormularioAvisoAEscolher30s();
            _trackIdAvisoAEscolher30s = null;
            _geracaoAvisoAEscolher30s = -1;
            _contextoJanelaAvisoAEscolher30s = null;
            _segundosEfetivosAvisoAEscolher30s = 0;
            _ultimoTickAvisoAEscolher30s = Stopwatch.GetTimestamp();
            if (haviaAviso)
            {
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=Cancelado TrackId={trackId?.ToString() ?? "null"} Motivo={motivo}");
                LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=BalaoFechado TrackId={trackId?.ToString() ?? "null"} Motivo={motivo}");
                if (motivo == "MUSICA_ESCOLHIDA" || motivo == "TROCA_FAIXA" || motivo == "FIM_NATURAL" || motivo == "SAIDA_AESCOLHER" || motivo == "FECHAMENTO")
                    LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=AvisoInvalidado TrackId={trackId?.ToString() ?? "null"} Motivo={motivo}");
            }
        }

        private void SuspenderAvisoAEscolher30sParaOperacao(string motivo)
        {
            _avisoAEscolher30sSuspenso = true;
            CancelarAvisoAEscolher30s(motivo);
        }

        private void RetomarAvisoAEscolher30sAposOperacao()
        {
            _avisoAEscolher30sSuspenso = false;
            _trackIdAvisoAEscolher30s = null;
            _segundosEfetivosAvisoAEscolher30s = 0;
            _ultimoTickAvisoAEscolher30s = Stopwatch.GetTimestamp();
            AtualizarElegibilidadeAviso30sParaFaixaAtual("FIM_OPERACAO");
        }

        private void ConfirmarApagarMusicaAvisada(long avisoId)
        {
            ContextoJanelaAvisoAEscolher30s contexto = _contextoJanelaAvisoAEscolher30s;
            if (_processandoRespostaAvisoAEscolher30s || _processandoSimAvisoAEscolher30s
                || contexto == null || contexto.AvisoId != avisoId)
                return;
            _processandoRespostaAvisoAEscolher30s = true;
            _processandoSimAvisoAEscolher30s = true;
            int? trackId = contexto.TrackId;
            long geracao = contexto.GeracaoReproducao;
            bool respostaValidada = false;
            try
            {
                Track alvo = trackId.HasValue
                    ? _allTracks?.FirstOrDefault(item => item != null && item.Id == trackId.Value)
                    : null;
                if (alvo == null || _player?.CurrentPlaybackTrackId != trackId || _player.PlaybackGeneration != geracao || !ListaVisualAtualEhAEscolher())
                {
                    CancelarAvisoAEscolher30s("TROCA_FAIXA");
                    return;
                }

                if (!VerificarElegibilidadeAviso30s(trackId.Value, geracao, true, "ANTES_SIM"))
                {
                    LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=AvisoAntigoInvalidado TrackId={trackId} AvisoId={avisoId} Motivo=MUSICA_JA_ESCOLHIDA");
                    CancelarAvisoAEscolher30s("MUSICA_ESCOLHIDA");
                    return;
                }

                respostaValidada = true;
                EsconderFormularioAvisoAEscolher30s();
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=Resposta Opcao=SIM Origem=MOUSE AvisoId={avisoId} TrackId={trackId}");
                _trackComErroAtual = alvo;
                BtnApagarErro_Click(this, EventArgs.Empty);
                bool removida = !_allTracks.Any(item => item != null && item.Id == trackId.Value);
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=Sim TrackId={trackId} AvisoId={avisoId} Resultado={(removida ? "SUCESSO" : "FALHA")}");
                if (!removida)
                {
                    lblStatus.Text = "Não foi possível apagar a música. Consulte o VER LOG.";
                    lblStatus.ForeColor = Color.Orange;
                    LogService.GravarEventoDiagnostico($"[AE-AVISO-TRAY] Evento=Falha Etapa=Sim Motivo=FaixaNaoRemovida AvisoId={avisoId}");
                }
                CancelarAvisoAEscolher30s("APAGAR");
            }
            catch (Exception ex)
            {
                LogService.GravarEventoDiagnostico($"[AE-AVISO-30S] Evento=FalhaEstadoJanela Motivo=FalhaNoProcessamentoSIM:{ex.GetType().Name}:{ex.Message} AvisoId={avisoId}");
                if (respostaValidada)
                {
                    CancelarAvisoAEscolher30s("APAGAR");
                    lblStatus.Text = "Não foi possível concluir a exclusão. Consulte o VER LOG.";
                    lblStatus.ForeColor = Color.Orange;
                }
            }
            finally
            {
                if (respostaValidada)
                    CancelarAvisoAEscolher30s("APAGAR");
                _processandoSimAvisoAEscolher30s = false;
                _processandoRespostaAvisoAEscolher30s = false;
            }
        }

        private void IrParaAEscolherAgoraAposScanner()
        {
            OcultarAvisoScanner();

            if (!_retornoAEscolherAposScanPendente)
                return;

            Track trackAtual = _player?.CurrentTrack;
            if (trackAtual == null ||
                (_trackIdRetornoAEscolherAposScan.HasValue &&
                 _trackIdRetornoAEscolherAposScan.Value != trackAtual.Id))
            {
                // A execução associada já mudou ou terminou; não reaproveitar uma pendência antiga.
                CancelarRetornoAEscolherAposScan();
                return;
            }

            if (ListaAtualEhAEscolher())
            {
                CancelarRetornoAEscolherAposScan();
                return;
            }

            // Consumir antes de parar: a parada é manual e não pode deixar uma segunda troca armada.
            CancelarRetornoAEscolherAposScan();
            _player.PararPorRemocaoManual("ScannerAvisoSim");

            int idAEscolher = _trackRepo.GetOrCreatePlaylist("AEscolher");
            Player_SolicitarTrocaDePlaylist(this, idAEscolher);
        }

         private void pnlControls_Resize(object sender, EventArgs e)
        {
            AjustarLayoutControlesInferiores();

            if (this.WindowState == FormWindowState.Normal)
            {
                this.FazSpectrum = true;
            }
        }

        private void btnVerLog_Click(object sender, EventArgs e)
        {
            try
            {
                LogService.GarantirArquivoDiagnostico();
                string caminho = LogService.CaminhoDiagnostico;
                if (!File.Exists(caminho))
                    throw new IOException("Não foi possível criar o arquivo de diagnóstico.");

                Process.Start(new ProcessStartInfo
                {
                    FileName = "notepad.exe",
                    Arguments = "\"" + caminho + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Não foi possível abrir o log de diagnóstico: " + ex.Message,
                    "VER LOG", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void btnScan_Click(object sender, EventArgs e)
        {
            var frm = new XP3.Forms.ScannerForm();

            // Se o scanner terminar com sucesso (DialogResult.OK)
            if (frm.ShowDialog() == DialogResult.OK)
            {
                // Carrega a playlist "AEscolher"
                try
                {
                    int idAEscolher = _trackRepo.GetOrCreatePlaylist("AEscolher");

                    // Salva no INI como a ÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºltima tocada
                    _currentPlaylistId = idAEscolher;
                    _iniService.Write("Player", "LastPlaylistId", _currentPlaylistId.ToString());

                    // Recarrega a lista na tela
                    LoadPlaylist();

                    // Toca a primeira mÃƒÆ’Ã†â€™Ãƒâ€šÃ‚Âºsica automaticamente
                    if (lvTracks.Items.Count > 0)
                    {
                        _player.PlayAutomatico(0);
                    }
                }
                catch (Exception ex)
                {
                    MessageBox.Show("Erro ao carregar lista AEscolher: " + ex.Message);
                }
            }
        }

        private void lblTempoAtual_MouseDown(object sender, MouseEventArgs e)
        {
            // SÃƒÂ³ aceita clique com o botÃƒÂ£o esquerdo
            if (e.Button == MouseButtons.Left)
            {
                // Inverte o estado
                _mostrarTempoRestante = !_mostrarTempoRestante;

                // ForÃƒÂ§a a tela a atualizar o relÃƒÂ³gio agora mesmo, sem esperar o Timer bater!
                TimerProgresso_Tick(null, null);
            }

        }

        private void Inicial_Resize(object sender, EventArgs e)
        {
            this.Minimizado = this.WindowState == FormWindowState.Minimized;
            AtualizarLayoutIndicadoresAvaliacaoAEscolher();
            if (this.WindowState == FormWindowState.Minimized)
            {
                this.Minimizado = true;
            }
        }

        #endregion

    }
}
