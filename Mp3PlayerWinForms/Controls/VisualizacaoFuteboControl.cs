using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace XP3.Controls
{
    public class VisualizacaoFuteboControl : UserControl
    {
        private enum CategoriaCorDancarino
        {
            Azul,
            Ciano,
            Verde,
            Amarelo,
            Laranja,
            Vermelho,
            Magenta
        }

        private const int PopulacaoInicial = 7;
        private const int PopulacaoMinima = 4;
        private const int PopulacaoMaximaAlvo = 28;
        private const int PopulacaoMaximaAbsoluta = 32;
        private const float VelocidadeMinima = 25f;
        private const float VelocidadeMaxima = 45f;
        private const float VelocidadeMinimaInteracao = 10f;
        private const float VelocidadeMaximaInteracao = 90f;
        private const float FatorVelocidadeAposBriga = 1.10f;
        private const float FatorVelocidadeAposDanca = 0.90f;
        private const float AlturaChao = 5f;
        private const float FatorTamanhoBase = 2.1f;
        private const float EspessuraPen = 1.875f;
        private const float AmplitudePuloMaxima = 14f;
        private const float GanhoPulo = 3f;
        private const float ExpoentePulo = 0.70f;
        private const float IntervaloNascimentoCalmo = 1.15f;
        private const float ReducaoIntervaloPorIntensidade = 0.97f;
        private const float IntervaloNascimentoMinimo = 0.18f;
        private const float FatorFft = 0.78f;
        private const int BandasMinimas = 24;
        private const int BandasMaximas = 48;
        private const float RaioBola = 8f;
        private const float GravidadeBola = 280f;
        private const float VelocidadeChuteHorizontal = 150f;
        private const float VelocidadeChuteVertical = -105f;
        private const float RestituicaoParede = 0.85f;
        private const float RestituicaoChao = 0.45f;
        private const float FatorAtritoRolagem = 0.985f;
        private const float LimiteQuiqueMinimo = 18f;
        private const float CooldownChute = 0.35f;
        private const float DuracaoAnimacaoChute = 0.15f;
        private const float DistanciaChuteBase = 8f;
        private const float JanelaChuteColetivo = 0.12f;
        private const float FatorForcaPorChutador = 0.55f;
        private const float FatorImpulsoVerticalPorChutador = 0.40f;
        private const float VelocidadeHorizontalMaxima = 450f;
        private const float VelocidadeSubidaMaxima = 300f;
        private const float AlturaMaximaParaReforco = 16f;
        private const float VelocidadeCabecadaHorizontal = 120f;
        private const float VelocidadeCabecadaVertical = -160f;
        private const float VelocidadeMinimaSubidaCabecada = -40f;
        private const float CooldownCabecada = 0.30f;
        private const float ToleranciaCabecada = 3f;
        private const float CooldownEncontroSegundos = 0.6f;
        private const float DuracaoDancaSegundos = 1.0f;
        private const float LarguraCorpoVisual = 12f;
        private const float SeparacaoMinimaEncontro = 8f;
        private const float SeparacaoMaximaEncontro = 14f;
        private const float FatorSeparacaoEncontro = 6.5f;
        private const float FatorAproximacaoEncontro = 12f;
        private const float DuracaoBrigaSegundos = 0.85f;
        private static readonly Color[] PaletaCores =
        {
            Color.Blue, Color.Cyan, Color.LimeGreen, Color.Yellow,
            Color.Orange, Color.Red, Color.Magenta
        };

        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Random _rng = new Random();
        private readonly List<DancarinoEstado> _dancarinos = new List<DancarinoEstado>();
        private readonly List<DancarinoEstado> _chutadoresPendentes = new List<DancarinoEstado>();
        private readonly Dictionary<int, Pen> _pens = new Dictionary<int, Pen>();
        private readonly Brush _titleBrush = new SolidBrush(Color.FromArgb(210, Color.White));
        private readonly Brush _bolaBrush = new SolidBrush(Color.WhiteSmoke);
        private readonly Pen _bolaPen = new Pen(Color.Black, 1f);
        private readonly BolaEstado _bola = new BolaEstado();
        private double _ultimoTempo;
        private bool _inicializado;
        private string _tituloMusica = string.Empty;
        private float _energiaLeftSuave;
        private float _energiaRightSuave;
        private float[] _perfilX = new float[0];
        private float[] _perfilEnergia = new float[0];
        private float _intensidadeGlobalSuavizada;
        private float _tempoDesdeUltimoNascimento;
        private bool _proximoNascePelaEsquerda = true;
        private int _ultimoTrackIdDaBola = -1;
        private bool _posicionamentoInicialBolaPendente;
        private int _proximoIdDancarino = 1;

        public event EventHandler DoubleClicked;

        public VisualizacaoFuteboControl()
        {
            BackColor = Color.Black;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            _ultimoTempo = _clock.Elapsed.TotalSeconds;
        }

        public string TituloMusica
        {
            get { return _tituloMusica; }
            set { _tituloMusica = value ?? string.Empty; Invalidate(); }
        }

        public void NovaMusica(int trackId)
        {
            _ultimoTrackIdDaBola = trackId;
            PointF posicaoInicial = ObterPosicaoInicialBola();
            _bola.X = posicaoInicial.X;
            _bola.Y = posicaoInicial.Y;
            _bola.VelocidadeX = 0f;
            _bola.VelocidadeY = 0f;
            _bola.Ativa = true;
            _bola.NoChao = true;
            _bola.JanelaReforcoChute = 0f;
            _bola.QuantidadeChutesColetivos = 0;
            _posicionamentoInicialBolaPendente = true;
            TentarAplicarPosicaoInicialBola();
            Invalidate();
        }

        private PointF ObterPosicaoInicialBola()
        {
            Rectangle areaUtil = ClientRectangle;
            float centroX = areaUtil.Left + areaUtil.Width * 0.5f;
            float chaoY = areaUtil.Bottom - AlturaChao;
            return new PointF(centroX, chaoY - RaioBola);
        }

        public void UpdateData(float[] fftData)
        {
            double agora = _clock.Elapsed.TotalSeconds;
            float dtDecorrido = (float)(agora - _ultimoTempo);
            _ultimoTempo = agora;
            if (dtDecorrido < 0f) dtDecorrido = 0f;
            float dtMovimento = Math.Min(0.1f, dtDecorrido);
            float dt = dtDecorrido;
            if (dt < 0f) dt = 0f;
            if (dt > 0.05f) dt = 0.05f;
            AtualizarPerfilMusical(fftData);
            AtualizarIntensidadeGlobal(dt);
            if (ClientSize.Width > 0 && ClientSize.Height > 0)
            {
                GarantirPopulacaoInicial();
                if (_posicionamentoInicialBolaPendente)
                {
                    if (!TentarAplicarPosicaoInicialBola())
                    {
                        Invalidate();
                        return;
                    }
                    _posicionamentoInicialBolaPendente = false;
                }
                AtualizarFisicaBola(dt);
                AtualizarDancarinos(dt, dtMovimento);
                AtualizarEncontros();
                AtualizarPopulacao(dt);
                AtualizarPosicaoBola();
            }
            Invalidate();
        }

        public void UpdateStereoData(float[] left, float[] right)
        {
            _energiaLeftSuave = SuavizarEnergia(_energiaLeftSuave, CalcularEnergia(left));
            _energiaRightSuave = SuavizarEnergia(_energiaRightSuave, CalcularEnergia(right));
        }

        private void AtualizarPerfilMusical(float[] fftData)
        {
            int quantidade = Math.Max(BandasMinimas, Math.Min(BandasMaximas, Math.Max(1, ClientSize.Width / 24)));
            if (_perfilX.Length != quantidade)
            {
                _perfilX = new float[quantidade];
                _perfilEnergia = new float[quantidade];
            }
            float esquerda = 4f;
            float direita = Math.Max(esquerda, ClientSize.Width - 4f);
            float largura = Math.Max(1f, direita - esquerda);
            float centro = esquerda + largura * 0.5f;
            int porLado = Math.Max(1, quantidade / 2);
            float espacamento = largura / (2f * porLado);
            int fimUtil = fftData == null ? 0 : Math.Max(1, (int)(fftData.Length * FatorFft));
            for (int i = 0; i < quantidade; i++)
            {
                int distancia = i == 0 ? 0 : (i + 1) / 2;
                bool direitaDoCentro = i > 0 && (i % 2) == 1;
                _perfilX[i] = centro + (direitaDoCentro ? distancia : -distancia) * espacamento;
                _perfilEnergia[i] = CalcularEnergiaFft(fftData, i, quantidade, fimUtil);
            }
            for (int i = 1; i < quantidade; i++)
            {
                float x = _perfilX[i];
                float energia = _perfilEnergia[i];
                int j = i - 1;
                while (j >= 0 && _perfilX[j] > x)
                {
                    _perfilX[j + 1] = _perfilX[j];
                    _perfilEnergia[j + 1] = _perfilEnergia[j];
                    j--;
                }
                _perfilX[j + 1] = x;
                _perfilEnergia[j + 1] = energia;
            }
        }

        private static float CalcularEnergiaFft(float[] fftData, int indice, int quantidade, int fimUtil)
        {
            if (fftData == null || fftData.Length == 0 || fimUtil <= 0) return 0f;
            float t0 = indice / (float)quantidade;
            float t1 = (indice + 1) / (float)quantidade;
            int inicio = Math.Min(fimUtil - 1, (int)(t0 * t0 * fimUtil));
            int fim = Math.Min(fftData.Length, (int)(t1 * t1 * fimUtil));
            if (fim <= inicio) fim = Math.Min(fftData.Length, inicio + 1);
            float soma = 0f;
            int validos = 0;
            for (int i = inicio; i < fim; i++)
            {
                float valor = fftData[i];
                if (!float.IsNaN(valor) && !float.IsInfinity(valor) && valor >= 0f)
                {
                    soma += valor;
                    validos++;
                }
            }
            float media = validos == 0 ? 0f : soma / validos;
            return (float)Math.Pow(Math.Max(0f, Math.Min(1f, media * 0.25f)), 0.6d);
        }

        private float EnergiaNaPosicaoX(float x)
        {
            if (_perfilX.Length == 0) return 0f;
            if (x <= _perfilX[0]) return _perfilEnergia[0];
            int ultimo = _perfilX.Length - 1;
            if (x >= _perfilX[ultimo]) return _perfilEnergia[ultimo];
            for (int i = 1; i < _perfilX.Length; i++)
            {
                if (x <= _perfilX[i])
                {
                    float intervalo = _perfilX[i] - _perfilX[i - 1];
                    float t = intervalo <= 0f ? 0f : (x - _perfilX[i - 1]) / intervalo;
                    return _perfilEnergia[i - 1] + (_perfilEnergia[i] - _perfilEnergia[i - 1]) * t;
                }
            }
            return _perfilEnergia[ultimo];
        }

        private static float CalcularEnergia(float[] samples)
        {
            if (samples == null || samples.Length == 0) return 0f;
            float soma = 0f;
            for (int i = 0; i < samples.Length; i++) soma += Math.Abs(samples[i]);
            return Math.Min(1f, soma / samples.Length);
        }

        private static float SuavizarEnergia(float anterior, float atual)
        {
            return anterior * 0.75f + atual * 0.25f;
        }

        private void AtualizarIntensidadeGlobal(float dt)
        {
            float media = 0f;
            for (int i = 0; i < _perfilEnergia.Length; i++) media += _perfilEnergia[i];
            if (_perfilEnergia.Length > 0) media /= _perfilEnergia.Length;
            float alvo = (float)Math.Pow(Math.Max(0f, Math.Min(1f, media)), 0.65d);
            float taxa = alvo > _intensidadeGlobalSuavizada ? 4f : 2f;
            float fator = 1f - (float)Math.Exp(-taxa * dt);
            _intensidadeGlobalSuavizada += (alvo - _intensidadeGlobalSuavizada) * fator;
        }

        private int PopulacaoAlvoAtual
        {
            get
            {
                int alvo = PopulacaoMinima + (int)Math.Round(_intensidadeGlobalSuavizada *
                    (PopulacaoMaximaAlvo - PopulacaoMinima));
                return Math.Max(PopulacaoMinima, Math.Min(PopulacaoMaximaAlvo, alvo));
            }
        }

        private void GarantirPopulacaoInicial()
        {
            if (_inicializado) return;
            _inicializado = true;
            float largura = Math.Max(1f, ClientSize.Width);
            for (int i = 0; i < PopulacaoInicial; i++)
            {
                DancarinoEstado estado = CriarDancarino();
                float espacamento = (largura + 36f) / PopulacaoInicial;
                estado.X = estado.Direcao > 0 ? -18f + i * espacamento : largura + 18f - i * espacamento;
                _dancarinos.Add(estado);
                _proximoNascePelaEsquerda = !_proximoNascePelaEsquerda;
            }
        }

        private DancarinoEstado CriarDancarino()
        {
            Color cor = CalcularCorNascimento();
            return new DancarinoEstado
            {
                Escala = 0.9f + (float)_rng.NextDouble() * 0.2f,
                Velocidade = VelocidadeMinima + (float)_rng.NextDouble() * (VelocidadeMaxima - VelocidadeMinima),
                VelocidadePasso = 5.5f + (float)_rng.NextDouble() * 2.5f,
                FasePasso = (float)(_rng.NextDouble() * Math.PI * 2d),
                FatorPulo = 0.85f + (float)_rng.NextDouble() * 0.3f,
                Cor = cor,
                Id = _proximoIdDancarino++,
                CategoriaCor = CalcularCategoriaCor(cor),
                Direcao = _proximoNascePelaEsquerda ? 1 : -1
            };
        }

        private float CalcularPosicaoPaletaNascimento()
        {
            float total = _energiaLeftSuave + _energiaRightSuave;
            if (total <= 0.0001f) return 3f;
            float balance = (_energiaRightSuave - _energiaLeftSuave) / total;
            balance = Math.Max(-1f, Math.Min(1f, balance * 1.5f));
            return (balance + 1f) * 3f;
        }

        private Color CalcularCorNascimento()
        {
            float posicao = CalcularPosicaoPaletaNascimento();
            int indice = Math.Min(PaletaCores.Length - 2, Math.Max(0, (int)Math.Floor(posicao)));
            return InterpolarCor(PaletaCores[indice], PaletaCores[indice + 1], posicao - indice);
        }

        private static CategoriaCorDancarino CalcularCategoriaCor(Color cor)
        {
            int melhorIndice = 0;
            int menorDistancia = int.MaxValue;
            for (int i = 0; i < PaletaCores.Length; i++)
            {
                int dr = cor.R - PaletaCores[i].R;
                int dg = cor.G - PaletaCores[i].G;
                int db = cor.B - PaletaCores[i].B;
                int distancia = dr * dr + dg * dg + db * db;
                if (distancia < menorDistancia)
                {
                    menorDistancia = distancia;
                    melhorIndice = i;
                }
            }
            return (CategoriaCorDancarino)melhorIndice;
        }

        private static Color InterpolarCor(Color a, Color b, float t)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(255,
                (int)(a.R + (b.R - a.R) * t),
                (int)(a.G + (b.G - a.G) * t),
                (int)(a.B + (b.B - a.B) * t));
        }

        private void AtualizarDancarinos(float dt, float dtMovimento)
        {
            float chao = ClientSize.Height - AlturaChao;
            for (int i = _dancarinos.Count - 1; i >= 0; i--)
            {
                DancarinoEstado estado = _dancarinos[i];
                estado.CooldownChute = Math.Max(0f, estado.CooldownChute - dt);
                estado.CooldownCabecada = Math.Max(0f, estado.CooldownCabecada - dt);
                estado.TempoAnimacaoChute = Math.Max(0f, estado.TempoAnimacaoChute - dt);
                estado.CooldownEncontro = Math.Max(0f, estado.CooldownEncontro - dt);
                if (estado.EmDanca)
                {
                    estado.TempoDanca = Math.Min(estado.DuracaoDanca, estado.TempoDanca + dt);
                    float progresso = estado.DuracaoDanca <= 0f
                        ? 1f
                        : estado.TempoDanca / estado.DuracaoDanca;
                    estado.AnguloDanca = Math.Min(360f, progresso * 360f);
                    AproximarXEncontro(estado, dt);
                }
                else if (estado.EmBriga)
                {
                    estado.TempoBriga = Math.Min(estado.DuracaoBriga, estado.TempoBriga + dt);
                    AproximarXEncontro(estado, dt);
                }
                else
                {
                    estado.X += estado.Velocidade * estado.Direcao * dtMovimento;
                }
                float energia = EnergiaNaPosicaoX(estado.X);
                float taxaEnergia = energia > estado.EnergiaMusicalAtual ? 8f : 3f;
                float fatorEnergia = 1f - (float)Math.Exp(-taxaEnergia * dt);
                estado.EnergiaMusicalAtual += (energia - estado.EnergiaMusicalAtual) * fatorEnergia;
                float fatorPasso = 0.85f + estado.EnergiaMusicalAtual * 0.75f;
                estado.FasePasso += estado.VelocidadePasso * Math.Min(1.6f, fatorPasso) * dt;
                float escalaAlvo = Math.Max(0.8f, Math.Min(1.35f, 0.8f + estado.EnergiaMusicalAtual * 0.75f));
                float taxa = 1f - (float)Math.Exp(-(escalaAlvo > estado.EscalaMusical ? 6f : 2.5f) * dt);
                estado.EscalaMusical += (escalaAlvo - estado.EscalaMusical) * taxa;
                estado.ChaoY = chao;
                bool saiuDireita = estado.Direcao > 0 && estado.X - 12f * estado.Escala > ClientSize.Width;
                bool saiuEsquerda = estado.Direcao < 0 && estado.X + 12f * estado.Escala < 0f;
                if (saiuDireita || saiuEsquerda) _dancarinos.RemoveAt(i);
            }
            AtualizarCabecadas();
            AplicarChutesColetivos(chao);
        }

        private void AtualizarEncontros()
        {
            LiberarInteracoesFinalizadasOuInvalidas();
            for (int i = 0; i < _dancarinos.Count; i++)
            {
                DancarinoEstado primeiro = _dancarinos[i];
                if (primeiro.EmDanca || primeiro.EmBriga || primeiro.CooldownEncontro > 0f) continue;

                for (int j = i + 1; j < _dancarinos.Count; j++)
                {
                    DancarinoEstado segundo = _dancarinos[j];
                    if (segundo.EmDanca || segundo.EmBriga || segundo.CooldownEncontro > 0f) continue;
                    if (!EstaoSeAproximando(primeiro, segundo)) continue;
                    if (Math.Abs(primeiro.X - segundo.X) > DistanciaParaEncontro(primeiro, segundo)) continue;

                    if (primeiro.CategoriaCor == segundo.CategoriaCor)
                        IniciarDanca(primeiro, segundo);
                    else
                        IniciarBriga(primeiro, segundo);
                }
            }
        }

        private bool EstaoSeAproximando(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            if (primeiro.Direcao == segundo.Direcao) return false;
            DancarinoEstado esquerda = primeiro.X <= segundo.X ? primeiro : segundo;
            DancarinoEstado direita = esquerda == primeiro ? segundo : primeiro;
            if (esquerda.Direcao <= 0 || direita.Direcao >= 0) return false;
            float velocidadeRelativa = direita.Velocidade * direita.Direcao
                - esquerda.Velocidade * esquerda.Direcao;
            return velocidadeRelativa < 0f;
        }

        private float DistanciaParaEncontro(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            float escalaMedia = (ObterEscalaVisual(primeiro) + ObterEscalaVisual(segundo)) * 0.5f;
            return Math.Max(SeparacaoMinimaEncontro,
                Math.Min(SeparacaoMaximaEncontro, escalaMedia * FatorSeparacaoEncontro));
        }

        private static void AproximarXEncontro(DancarinoEstado estado, float dt)
        {
            float fator = 1f - (float)Math.Exp(-FatorAproximacaoEncontro * dt);
            estado.X += (estado.XEncontro - estado.X) * fator;
            if (Math.Abs(estado.XEncontro - estado.X) < 0.1f)
                estado.X = estado.XEncontro;
        }

        private void IniciarDanca(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            primeiro.EmDanca = true;
            segundo.EmDanca = true;
            primeiro.ParceiroId = segundo.Id;
            segundo.ParceiroId = primeiro.Id;
            primeiro.TempoDanca = 0f;
            segundo.TempoDanca = 0f;
            primeiro.DuracaoDanca = DuracaoDancaSegundos;
            segundo.DuracaoDanca = DuracaoDancaSegundos;
            primeiro.AnguloDanca = 0f;
            segundo.AnguloDanca = 0f;

            DancarinoEstado esquerda = primeiro.X <= segundo.X ? primeiro : segundo;
            DancarinoEstado direita = esquerda == primeiro ? segundo : primeiro;
            float centro = (esquerda.X + direita.X) * 0.5f;
            float separacao = SeparacaoVisualEncontro(esquerda, direita);
            esquerda.XEncontro = centro - separacao;
            direita.XEncontro = centro + separacao;
        }

        private void IniciarBriga(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            primeiro.EmBriga = true;
            segundo.EmBriga = true;
            primeiro.ParceiroId = segundo.Id;
            segundo.ParceiroId = primeiro.Id;
            primeiro.TempoBriga = 0f;
            segundo.TempoBriga = 0f;
            primeiro.DuracaoBriga = DuracaoBrigaSegundos;
            segundo.DuracaoBriga = primeiro.DuracaoBriga;

            DancarinoEstado esquerda = primeiro.X <= segundo.X ? primeiro : segundo;
            DancarinoEstado direita = esquerda == primeiro ? segundo : primeiro;
            float centro = (esquerda.X + direita.X) * 0.5f;
            float separacao = SeparacaoVisualEncontro(esquerda, direita);
            esquerda.XEncontro = centro - separacao;
            direita.XEncontro = centro + separacao;
        }

        private float SeparacaoVisualEncontro(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            float larguraMedia = (LarguraCorpoVisual * ObterEscalaVisual(primeiro)
                + LarguraCorpoVisual * ObterEscalaVisual(segundo)) * 0.5f;
            return Math.Max(SeparacaoMinimaEncontro,
                Math.Min(SeparacaoMaximaEncontro, larguraMedia * 0.55f));
        }

        private void LiberarInteracoesFinalizadasOuInvalidas()
        {
            for (int i = 0; i < _dancarinos.Count; i++)
            {
                DancarinoEstado primeiro = _dancarinos[i];
                if (!primeiro.EmDanca && !primeiro.EmBriga) continue;
                DancarinoEstado segundo = EncontrarDancarino(primeiro.ParceiroId);
                if (segundo == null || segundo.ParceiroId != primeiro.Id
                    || (!segundo.EmDanca && !segundo.EmBriga))
                {
                    LimparDanca(primeiro);
                    continue;
                }
                if (primeiro.EmBriga && segundo.EmBriga)
                {
                    if ((primeiro.TempoBriga >= primeiro.DuracaoBriga
                        || segundo.TempoBriga >= segundo.DuracaoBriga)
                        && primeiro.Id < segundo.Id)
                        FinalizarBriga(primeiro, segundo);
                }
                else if (primeiro.EmDanca && segundo.EmDanca
                    && (primeiro.TempoDanca >= primeiro.DuracaoDanca
                        || segundo.TempoDanca >= segundo.DuracaoDanca))
                {
                    EncerrarDanca(primeiro, segundo);
                }
            }
        }

        private DancarinoEstado EncontrarDancarino(int id)
        {
            for (int i = 0; i < _dancarinos.Count; i++)
                if (_dancarinos[i].Id == id) return _dancarinos[i];
            return null;
        }

        private void EncerrarDanca(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            if (primeiro == null || segundo == null || primeiro.Id >= segundo.Id)
                return;

            primeiro.Velocidade = LimitarVelocidadeInteracao(
                primeiro.Velocidade * FatorVelocidadeAposDanca);
            segundo.Velocidade = LimitarVelocidadeInteracao(
                segundo.Velocidade * FatorVelocidadeAposDanca);
            LimparDanca(primeiro);
            LimparDanca(segundo);
        }

        private void FinalizarBriga(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            if (primeiro == null || segundo == null
                || !primeiro.EmBriga || !segundo.EmBriga
                || primeiro.ParceiroId != segundo.Id
                || segundo.ParceiroId != primeiro.Id
                || primeiro.Id >= segundo.Id)
                return;

            primeiro.Velocidade = LimitarVelocidadeInteracao(
                primeiro.Velocidade * FatorVelocidadeAposBriga);
            segundo.Velocidade = LimitarVelocidadeInteracao(
                segundo.Velocidade * FatorVelocidadeAposBriga);
            primeiro.Direcao *= -1;
            segundo.Direcao *= -1;
            LimparDanca(primeiro);
            LimparDanca(segundo);
        }

        private static float LimitarVelocidadeInteracao(float velocidade)
        {
            return Math.Max(VelocidadeMinimaInteracao,
                Math.Min(VelocidadeMaximaInteracao, velocidade));
        }

        private static void LimparDanca(DancarinoEstado estado)
        {
            estado.EmDanca = false;
            estado.EmBriga = false;
            estado.ParceiroId = -1;
            estado.CooldownEncontro = CooldownEncontroSegundos;
            estado.TempoDanca = 0f;
            estado.DuracaoDanca = 0f;
            estado.AnguloDanca = 0f;
            estado.TempoBriga = 0f;
            estado.DuracaoBriga = 0f;
        }

        private void AtualizarPopulacao(float dt)
        {
            _tempoDesdeUltimoNascimento += dt;
            if (_dancarinos.Count >= PopulacaoMaximaAbsoluta || _dancarinos.Count >= PopulacaoAlvoAtual) return;
            float intervalo = Math.Max(IntervaloNascimentoMinimo,
                Math.Min(IntervaloNascimentoCalmo,
                    IntervaloNascimentoCalmo - _intensidadeGlobalSuavizada * ReducaoIntervaloPorIntensidade));
            if (_tempoDesdeUltimoNascimento < intervalo) return;
            DancarinoEstado estado = CriarDancarino();
            estado.X = estado.Direcao > 0
                ? -14f * estado.Escala - _dancarinos.Count * 2f
                : ClientSize.Width + 14f * estado.Escala + _dancarinos.Count * 2f;
            estado.ChaoY = ClientSize.Height - AlturaChao;
            _dancarinos.Add(estado);
            _proximoNascePelaEsquerda = !_proximoNascePelaEsquerda;
            _tempoDesdeUltimoNascimento -= intervalo;
        }

        private void AtualizarPosicaoBola()
        {
            if (!_bola.Ativa) return;
            float chao = ClientSize.Height - AlturaChao;
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;

            _bola.X = Math.Max(RaioBola, Math.Min(ClientSize.Width - RaioBola, _bola.X));
            _bola.Y = Math.Max(RaioBola, Math.Min(chao - RaioBola, _bola.Y));
            if (_bola.Y >= chao - RaioBola)
            {
                _bola.Y = chao - RaioBola;
                _bola.NoChao = true;
                if (Math.Abs(_bola.VelocidadeY) < LimiteQuiqueMinimo) _bola.VelocidadeY = 0f;
            }
        }

        private bool TentarAplicarPosicaoInicialBola()
        {
            if (!_bola.Ativa || ClientRectangle.Width <= 0 || ClientRectangle.Height <= 0)
                return false;

            PointF posicaoInicial = ObterPosicaoInicialBola();
            _bola.X = posicaoInicial.X;
            _bola.Y = posicaoInicial.Y;
            _bola.NoChao = true;
            return true;
        }

        private void AtualizarFisicaBola(float dt)
        {
            if (!_bola.Ativa || dt <= 0f) return;

            float chao = ClientSize.Height - AlturaChao;
            _bola.JanelaReforcoChute = Math.Max(0f, _bola.JanelaReforcoChute - dt);
            if (_bola.JanelaReforcoChute <= 0f) _bola.QuantidadeChutesColetivos = 0;
            _bola.NoChao = false;
            _bola.VelocidadeY += GravidadeBola * dt;
            _bola.X += _bola.VelocidadeX * dt;
            _bola.Y += _bola.VelocidadeY * dt;

            if (_bola.X - RaioBola <= 0f)
            {
                _bola.X = RaioBola;
                _bola.VelocidadeX = Math.Abs(_bola.VelocidadeX) * RestituicaoParede;
            }
            else if (_bola.X + RaioBola >= ClientSize.Width)
            {
                _bola.X = ClientSize.Width - RaioBola;
                _bola.VelocidadeX = -Math.Abs(_bola.VelocidadeX) * RestituicaoParede;
            }

            if (_bola.Y - RaioBola <= 0f)
            {
                _bola.Y = RaioBola;
                _bola.VelocidadeY = Math.Abs(_bola.VelocidadeY) * 0.6f;
            }

            if (_bola.Y + RaioBola >= chao)
            {
                _bola.Y = chao - RaioBola;
                if (_bola.VelocidadeY > 0f)
                    _bola.VelocidadeY = -_bola.VelocidadeY * RestituicaoChao;

                if (Math.Abs(_bola.VelocidadeY) < LimiteQuiqueMinimo)
                    _bola.VelocidadeY = 0f;

                _bola.NoChao = true;
                _bola.VelocidadeX *= (float)Math.Pow(FatorAtritoRolagem, dt * 60f);
                if (Math.Abs(_bola.VelocidadeX) < 0.5f) _bola.VelocidadeX = 0f;
            }
        }

        private void AplicarChutesColetivos(float chao)
        {
            _chutadoresPendentes.Clear();
            for (int i = 0; i < _dancarinos.Count; i++)
            {
                DancarinoEstado estado = _dancarinos[i];
                if (PodeChutar(estado, chao)) _chutadoresPendentes.Add(estado);
            }
            if (_chutadoresPendentes.Count == 0) return;

            int quantidade = _chutadoresPendentes.Count;
            if (_bola.JanelaReforcoChute <= 0f) _bola.QuantidadeChutesColetivos = 0;
            _bola.QuantidadeChutesColetivos += quantidade;

            float fatorQuantidade = Math.Min(2.8f,
                1f + FatorForcaPorChutador * (quantidade - 1));
            int somaDirecoes = 0;
            for (int i = 0; i < _chutadoresPendentes.Count; i++)
                somaDirecoes += _chutadoresPendentes[i].Direcao;
            float impulsoHorizontal = somaDirecoes * VelocidadeChuteHorizontal * fatorQuantidade;

            float fatorVertical = Math.Min(2.8f,
                1f + FatorImpulsoVerticalPorChutador * (quantidade - 1));
            float impulsoVertical = VelocidadeChuteVertical * fatorVertical;
            _bola.VelocidadeX = Limitar(_bola.VelocidadeX + impulsoHorizontal,
                -VelocidadeHorizontalMaxima, VelocidadeHorizontalMaxima);
            _bola.VelocidadeY = Math.Max(-VelocidadeSubidaMaxima,
                _bola.VelocidadeY + impulsoVertical);
            _bola.NoChao = false;
            _bola.JanelaReforcoChute = JanelaChuteColetivo;

            for (int i = 0; i < _chutadoresPendentes.Count; i++)
            {
                DancarinoEstado estado = _chutadoresPendentes[i];
                estado.CooldownChute = CooldownChute;
                estado.TempoAnimacaoChute = DuracaoAnimacaoChute;
            }
        }

        private void AtualizarCabecadas()
        {
            if (!_bola.Ativa || _bola.NoChao || _bola.VelocidadeY < -20f) return;

            for (int i = 0; i < _dancarinos.Count; i++)
            {
                DancarinoEstado estado = _dancarinos[i];
                if (estado.EmDanca || estado.EmBriga) continue;
                if (estado.CooldownCabecada > 0f) continue;

                PointF centroCabeca = ObterCentroCabeca(estado);
                float escala = ObterEscalaVisual(estado);
                float raioCabeca = 3.5f * escala;
                float dx = _bola.X - centroCabeca.X;
                float dy = _bola.Y - centroCabeca.Y;
                float raioColisao = RaioBola + raioCabeca + ToleranciaCabecada;
                if (dx * dx + dy * dy > raioColisao * raioColisao) continue;

                _bola.VelocidadeX = Limitar(_bola.VelocidadeX +
                    estado.Direcao * VelocidadeCabecadaHorizontal,
                    -VelocidadeHorizontalMaxima, VelocidadeHorizontalMaxima);
                _bola.VelocidadeY = Math.Max(-VelocidadeSubidaMaxima,
                    Math.Min(VelocidadeMinimaSubidaCabecada,
                        _bola.VelocidadeY + VelocidadeCabecadaVertical));
                _bola.NoChao = false;
                estado.CooldownCabecada = CooldownCabecada;
            }
        }

        private bool PodeChutar(DancarinoEstado estado, float chao)
        {
            if (!_bola.Ativa || estado.EmDanca || estado.EmBriga || estado.CooldownChute > 0f) return false;

            float escalaVisual = estado.Escala * estado.EscalaMusical * FatorTamanhoBase;
            float distanciaChute = DistanciaChuteBase + 8f * escalaVisual;
            float distanciaVertical = Math.Abs((chao - RaioBola) - _bola.Y);
            bool podeReforcar = _bola.JanelaReforcoChute > 0f &&
                distanciaVertical <= AlturaMaximaParaReforco;
            float limiteVertical = _bola.NoChao ? 12f : AlturaMaximaParaReforco;
            if ((!_bola.NoChao && !podeReforcar) ||
                Math.Abs(estado.X - _bola.X) > distanciaChute || distanciaVertical > limiteVertical) return false;

            bool estaAFrente = estado.Direcao > 0 ? estado.X <= _bola.X : estado.X >= _bola.X;
            return estaAFrente;
        }

        private static float Limitar(float valor, float minimo, float maximo)
        {
            return Math.Max(minimo, Math.Min(maximo, valor));
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_posicionamentoInicialBolaPendente)
                TentarAplicarPosicaoInicialBola();
            else
                AtualizarPosicaoBola();
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (DoubleClicked != null) DoubleClicked(this, e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (_posicionamentoInicialBolaPendente)
                TentarAplicarPosicaoInicialBola();
            for (int i = 0; i < _dancarinos.Count; i++) DesenharDancarino(e.Graphics, _dancarinos[i]);
            if (_bola.Ativa)
            {
                e.Graphics.FillEllipse(_bolaBrush, _bola.X - RaioBola, _bola.Y - RaioBola,
                    RaioBola * 2f, RaioBola * 2f);
                e.Graphics.DrawEllipse(_bolaPen, _bola.X - RaioBola, _bola.Y - RaioBola,
                    RaioBola * 2f, RaioBola * 2f);
            }
            if (!string.IsNullOrWhiteSpace(_tituloMusica)) e.Graphics.DrawString(_tituloMusica, Font, _titleBrush, 8f, 3f);
        }

        private void DesenharDancarino(Graphics g, DancarinoEstado estado)
        {
            float escala = ObterEscalaVisual(estado);
            float energia = Math.Max(0f, Math.Min(1f, estado.EnergiaMusicalAtual));
            float energiaPulo = Math.Max(0f, Math.Min(1f,
                _intensidadeGlobalSuavizada * GanhoPulo * 0.75f + energia * 0.25f));
            float amplitudePulo = Math.Min(AmplitudePuloMaxima,
                (float)Math.Pow(energiaPulo, ExpoentePulo) * AmplitudePuloMaxima * estado.FatorPulo);
            float raiz = ObterRaizDancarino(estado, energia, amplitudePulo);
            float cabecaY = raiz - 25f * escala;
            float raio = 3.5f * escala;
            float ombroY = raiz - 18f * escala;
            float quadrilY = raiz - 9f * escala;
            float membro = 6f * escala;
            float passo = (float)Math.Sin(estado.FasePasso);
            float fatorPerna = 0.7f + energia * 0.75f;
            float fatorBraco = 0.75f + energia * 0.75f;
            Pen pen = ObterPen(estado.Cor);
            GraphicsState estadoGrafico = null;
            if (estado.EmDanca)
            {
                float progresso = estado.DuracaoDanca <= 0f
                    ? 0f
                    : Math.Max(0f, Math.Min(1f, estado.TempoDanca / estado.DuracaoDanca));
                float sentidoGiro = estado.Id < estado.ParceiroId ? 1f : -1f;
                float angulo = progresso * (float)(Math.PI * 2d) * sentidoGiro;
                float escalaX = (float)Math.Cos(angulo);
                if (Math.Abs(escalaX) < 0.15f)
                    escalaX = escalaX < 0f ? -0.15f : 0.15f;
                float pivoY = raiz - 12f * escala;
                estadoGrafico = g.Save();
                g.TranslateTransform(estado.X, pivoY);
                g.ScaleTransform(escalaX, 1f);
                g.TranslateTransform(-estado.X, -pivoY);
            }

            try
            {
                float golpe = estado.EmBriga && estado.DuracaoBriga > 0f
                    ? 0.5f + 0.5f * (float)Math.Sin(estado.TempoBriga / estado.DuracaoBriga * Math.PI * 4d)
                    : 0f;
                float ladoParceiro = estado.Direcao > 0 ? 1f : -1f;
                g.DrawEllipse(pen, estado.X - raio, cabecaY - raio, raio * 2f, raio * 2f);
                g.DrawLine(pen, estado.X, cabecaY + raio, estado.X, quadrilY);
                if (estado.EmBriga)
                {
                    float alcanceGolpe = membro * (1f + golpe * 0.9f);
                    float alcanceRecuo = membro * (1f - golpe * 0.2f);
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X + ladoParceiro * alcanceGolpe,
                        ombroY + membro * 0.8f);
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X - ladoParceiro * alcanceRecuo,
                        ombroY + membro);
                }
                else
                {
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X - membro + passo * 4f * fatorBraco * escala, ombroY + membro);
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X + membro - passo * 4f * fatorBraco * escala, ombroY + membro);
                }
                g.DrawLine(pen, estado.X, quadrilY,
                    estado.X - membro + passo * 3.5f * fatorPerna * escala, raiz);
                g.DrawLine(pen, estado.X, quadrilY,
                    estado.X + membro - passo * 3.5f * fatorPerna * escala, raiz);
            }
            finally
            {
                if (estadoGrafico != null) g.Restore(estadoGrafico);
            }
        }

        private float ObterEscalaVisual(DancarinoEstado estado)
        {
            return estado.Escala * estado.EscalaMusical * FatorTamanhoBase;
        }

        private float ObterRaizDancarino(DancarinoEstado estado, float energia, float amplitudePulo)
        {
            return (estado.ChaoY > 0f ? estado.ChaoY : ClientSize.Height - AlturaChao)
                - Math.Abs((float)Math.Sin(estado.FasePasso)) * (0.5f + energia)
                - Math.Max(0f, (float)Math.Sin(estado.FasePasso)) * amplitudePulo;
        }

        private PointF ObterCentroCabeca(DancarinoEstado estado)
        {
            float escala = ObterEscalaVisual(estado);
            float energia = Math.Max(0f, Math.Min(1f, estado.EnergiaMusicalAtual));
            float energiaPulo = Math.Max(0f, Math.Min(1f,
                _intensidadeGlobalSuavizada * GanhoPulo * 0.75f + energia * 0.25f));
            float amplitudePulo = Math.Min(AmplitudePuloMaxima,
                (float)Math.Pow(energiaPulo, ExpoentePulo) * AmplitudePuloMaxima * estado.FatorPulo);
            float raiz = ObterRaizDancarino(estado, energia, amplitudePulo);
            return new PointF(estado.X, raiz - 25f * escala);
        }

        private Pen ObterPen(Color cor)
        {
            int chave = cor.ToArgb();
            Pen pen;
            if (!_pens.TryGetValue(chave, out pen))
            {
                pen = new Pen(cor, EspessuraPen);
                _pens.Add(chave, pen);
            }
            return pen;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Pen pen in _pens.Values) pen.Dispose();
                _titleBrush.Dispose();
                _bolaBrush.Dispose();
                _bolaPen.Dispose();
            }
            base.Dispose(disposing);
        }

        private sealed class BolaEstado
        {
            public float X;
            public float Y;
            public float VelocidadeX;
            public float VelocidadeY;
            public bool Ativa;
            public bool NoChao;
            public float JanelaReforcoChute;
            public int QuantidadeChutesColetivos;
        }

        private sealed class DancarinoEstado
        {
            public float X;
            public float ChaoY;
            public float Escala;
            public float EscalaMusical = 0.8f;
            public float EnergiaMusicalAtual;
            public float FatorPulo;
            public float Velocidade;
            public float FasePasso;
            public float VelocidadePasso;
            public Color Cor;
            public int Direcao;
            public int Id;
            public CategoriaCorDancarino CategoriaCor;
            public bool EmDanca;
            public int ParceiroId = -1;
            public float CooldownEncontro;
            public float TempoDanca;
            public float DuracaoDanca;
            public float AnguloDanca;
            public float XEncontro;
            public bool EmBriga;
            public float TempoBriga;
            public float DuracaoBriga;
            public float CooldownChute;
            public float TempoAnimacaoChute;
            public float CooldownCabecada;
        }
    }
}
