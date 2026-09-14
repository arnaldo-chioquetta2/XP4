using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace XP3.Controls
{
    public class VisualizacaoDancarinosControl : UserControl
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

        private enum TipoEncontroDancarino
        {
            Nenhum,
            MesmaCor,
            TonsDiferentes,
            CoresDiferentes
        }

        private const int PopulacaoInicial = 7;
        private const int PopulacaoMinima = 4;
        private const int PopulacaoMaximaAlvo = 28;
        private const int PopulacaoMaximaAbsoluta = 32;
        private const float VelocidadeMinima = 25f;
        private const float VelocidadeMaxima = 45f;
        private const float AlturaChao = 5f;
        private const float FatorTamanhoBase = 2.1f;
        private const float EspessuraPenBase = 1.25f;
        private const float FatorEspessuraPen = 1.5f;
        private const float AmplitudePuloMaxima = 14f;
        private const float GanhoPulo = 3f;
        private const float ExpoentePulo = 0.70f;
        private const float CooldownEncontroSegundos = 0.6f;
        private const float DuracaoDancaSegundos = 1.0f;
        private const float DistanciaCorMesmaCategoriaThreshold = 9000f;
        private const float PercentualMisturaTons = 0.12f;
        private const float PercentualMisturaBriga = 0.25f;
        private const float DuracaoBrigaSegundos = 0.85f;
        private const float LarguraCorpoVisual = 12f;
        private const float SeparacaoMinimaEncontro = 8f;
        private const float SeparacaoMaximaEncontro = 14f;
        private const float FatorSeparacaoEncontro = 6.5f;
        private const float FatorAproximacaoEncontro = 12f;
        private const float IntervaloNascimentoCalmo = 1.15f;
        private const float ReducaoIntervaloPorIntensidade = 0.97f;
        private const float IntervaloNascimentoMinimo = 0.18f;
        private const float FatorFft = 0.78f;
        private const int BandasMinimas = 24;
        private const int BandasMaximas = 48;
        private static readonly Color[] PaletaCores =
        {
            Color.Blue,
            Color.Cyan,
            Color.LimeGreen,
            Color.Yellow,
            Color.Orange,
            Color.Red,
            Color.Magenta
        };
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Random _rng = new Random();
        private readonly List<DancarinoEstado> _dancarinos = new List<DancarinoEstado>();
        private readonly Dictionary<int, Pen> _pens = new Dictionary<int, Pen>();
        private readonly Brush _titleBrush = new SolidBrush(Color.FromArgb(210, Color.White));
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
        private int _proximoIdDancarino = 1;

        public event EventHandler DoubleClicked;

        public VisualizacaoDancarinosControl()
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
            set
            {
                _tituloMusica = value ?? string.Empty;
                Invalidate();
            }
        }

        public void UpdateData(float[] ignoredAudioData)
        {
            double agora = _clock.Elapsed.TotalSeconds;
            float dt = (float)(agora - _ultimoTempo);
            _ultimoTempo = agora;
            if (dt < 0f) dt = 0f;
            if (dt > 0.1f) dt = 0.1f;

            AtualizarPerfilMusical(ignoredAudioData);
            AtualizarIntensidadeGlobal(dt);

            if (ClientSize.Width > 0 && ClientSize.Height > 0)
            {
                GarantirPopulacaoInicial();
                AtualizarDancarinos(dt);
                AtualizarEncontros();
                AtualizarPopulacao(dt);
            }

            Invalidate();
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
            float centro = esquerda + largura / 2f;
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
            if (fftData == null || fftData.Length == 0 || fimUtil <= 0)
                return 0f;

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
            float energia = Math.Min(1f, media * 0.25f);
            return (float)Math.Pow(Math.Max(0f, energia), 0.6d);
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
            float t = posicao - indice;
            return InterpolarCor(PaletaCores[indice], PaletaCores[indice + 1], t);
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
            return Color.FromArgb(255, (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));
        }

        private Pen ObterPen(Color cor)
        {
            int chave = cor.ToArgb();
            Pen pen;
            if (!_pens.TryGetValue(chave, out pen))
            {
                pen = new Pen(cor, EspessuraPenBase * FatorEspessuraPen);
                _pens.Add(chave, pen);
            }
            return pen;
        }

        public void UpdateStereoData(float[] left, float[] right)
        {
            _energiaLeftSuave = SuavizarEnergia(_energiaLeftSuave, CalcularEnergia(left));
            _energiaRightSuave = SuavizarEnergia(_energiaRightSuave, CalcularEnergia(right));
        }

        private static float CalcularEnergia(float[] samples)
        {
            if (samples == null || samples.Length == 0)
                return 0f;

            float soma = 0f;
            for (int i = 0; i < samples.Length; i++)
                soma += Math.Abs(samples[i]);
            return soma / samples.Length;
        }

        private static float SuavizarEnergia(float anterior, float atual)
        {
            return anterior * 0.75f + atual * 0.25f;
        }

        protected override void OnDoubleClick(EventArgs e)
        {
            base.OnDoubleClick(e);
            if (DoubleClicked != null) DoubleClicked(this, e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(Color.Black);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            for (int i = 0; i < _dancarinos.Count; i++)
            {
                DesenharDancarino(g, _dancarinos[i]);
            }

            if (!string.IsNullOrWhiteSpace(_tituloMusica))
            {
                g.DrawString(_tituloMusica, Font, _titleBrush, 8f, 3f);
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
                estado.X = estado.Direcao > 0
                    ? -18f + i * espacamento
                    : largura + 18f - i * espacamento;
                estado.FasePasso = (float)(_rng.NextDouble() * Math.PI * 2d);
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
                Id = _proximoIdDancarino++,
                Cor = cor,
                CategoriaCor = CalcularCategoriaCor(cor),
                Direcao = _proximoNascePelaEsquerda ? 1 : -1,
                ParceiroId = -1,
                TipoEncontro = TipoEncontroDancarino.Nenhum
            };
        }

        private void AtualizarDancarinos(float dt)
        {
            float chao = ClientSize.Height - AlturaChao;
            for (int i = _dancarinos.Count - 1; i >= 0; i--)
            {
                DancarinoEstado estado = _dancarinos[i];
                estado.CooldownEncontro = Math.Max(0f, estado.CooldownEncontro - dt);
                if (estado.EmEncontro
                    && estado.TipoEncontro != TipoEncontroDancarino.Nenhum)
                {
                    estado.TempoEncontro = Math.Min(estado.DuracaoEncontro, estado.TempoEncontro + dt);
                    float progresso = estado.DuracaoEncontro <= 0f
                        ? 1f
                        : estado.TempoEncontro / estado.DuracaoEncontro;
                    estado.AnguloDanca = Math.Min(360f, progresso * 360f);
                    AproximarXEncontro(estado, dt);
                }
                else
                {
                    estado.X += estado.Velocidade * estado.Direcao * dt;
                }
                float energia = EnergiaNaPosicaoX(estado.X);
                float taxaEnergia = energia > estado.EnergiaMusicalAtual ? 8f : 3f;
                float fatorEnergia = 1f - (float)Math.Exp(-taxaEnergia * dt);
                estado.EnergiaMusicalAtual += (energia - estado.EnergiaMusicalAtual) * fatorEnergia;
                float energiaSuave = estado.EnergiaMusicalAtual;
                float fatorPasso = 0.85f + energiaSuave * 0.75f;
                fatorPasso = Math.Max(0.85f, Math.Min(1.6f, fatorPasso));
                estado.FasePasso += estado.VelocidadePasso * fatorPasso * dt;
                float escalaAlvo = 0.8f + energiaSuave * 0.75f;
                escalaAlvo = Math.Max(0.8f, Math.Min(1.35f, escalaAlvo));
                float taxa = escalaAlvo > estado.EscalaMusical ? 6f : 2.5f;
                float fator = 1f - (float)Math.Exp(-taxa * dt);
                estado.EscalaMusical += (escalaAlvo - estado.EscalaMusical) * fator;
                estado.ChaoY = chao;
                bool saiuPelaDireita = estado.Direcao > 0
                    && estado.X - 12f * estado.Escala > ClientSize.Width;
                bool saiuPelaEsquerda = estado.Direcao < 0
                    && estado.X + 12f * estado.Escala < 0f;
                if (saiuPelaDireita || saiuPelaEsquerda)
                {
                    RemoverDancarinoEReferencia(i);
                }
            }
        }

        private void AtualizarEncontros()
        {
            LiberarEncontrosInvalidosOuAfastados();

            for (int i = 0; i < _dancarinos.Count; i++)
            {
                DancarinoEstado primeiro = _dancarinos[i];
                if (primeiro.EmEncontro || primeiro.CooldownEncontro > 0f)
                    continue;

                for (int j = i + 1; j < _dancarinos.Count; j++)
                {
                    DancarinoEstado segundo = _dancarinos[j];
                    if (segundo.EmEncontro || segundo.CooldownEncontro > 0f)
                        continue;

                    if (!EstaoSeAproximando(primeiro, segundo))
                        continue;

                    if (Math.Abs(primeiro.X - segundo.X) > DistanciaParaEncontro(primeiro, segundo))
                        continue;

                    IniciarEncontro(primeiro, segundo);
                    break;
                }
            }
        }

        private bool EstaoSeAproximando(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            if (primeiro.Direcao == segundo.Direcao)
                return false;

            DancarinoEstado esquerda;
            DancarinoEstado direita;
            if (Math.Abs(primeiro.X - segundo.X) < 0.01f)
            {
                if (primeiro.Direcao > 0 && segundo.Direcao < 0)
                {
                    esquerda = primeiro;
                    direita = segundo;
                }
                else if (segundo.Direcao > 0 && primeiro.Direcao < 0)
                {
                    esquerda = segundo;
                    direita = primeiro;
                }
                else
                {
                    return false;
                }
            }
            else
            {
                esquerda = primeiro.X < segundo.X ? primeiro : segundo;
                direita = esquerda == primeiro ? segundo : primeiro;
            }
            if (esquerda.Direcao <= 0 || direita.Direcao >= 0)
                return false;

            float velocidadeRelativa = direita.Velocidade * direita.Direcao
                - esquerda.Velocidade * esquerda.Direcao;
            return velocidadeRelativa < 0f;
        }

        private float DistanciaParaEncontro(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            float larguraPrimeiro = LarguraCorpoVisual * EscalaVisual(primeiro);
            float larguraSegundo = LarguraCorpoVisual * EscalaVisual(segundo);
            return larguraPrimeiro * 0.5f + larguraSegundo * 0.5f + 3f;
        }

        private float SeparacaoVisualEncontro(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            float escalaMedia = (EscalaVisual(primeiro) + EscalaVisual(segundo)) * 0.5f;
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

        private static float EscalaVisual(DancarinoEstado estado)
        {
            return estado.Escala * estado.EscalaMusical * FatorTamanhoBase;
        }

        private void IniciarEncontro(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            primeiro.EmEncontro = true;
            segundo.EmEncontro = true;
            primeiro.ParceiroId = segundo.Id;
            segundo.ParceiroId = primeiro.Id;
            TipoEncontroDancarino tipo = ClassificarTipoEncontro(primeiro, segundo);
            primeiro.TipoEncontro = tipo;
            segundo.TipoEncontro = tipo;
            if (tipo == TipoEncontroDancarino.MesmaCor
                || tipo == TipoEncontroDancarino.TonsDiferentes)
            {
                primeiro.TempoEncontro = 0f;
                segundo.TempoEncontro = 0f;
                primeiro.DuracaoEncontro = DuracaoDancaSegundos;
                segundo.DuracaoEncontro = primeiro.DuracaoEncontro;
                primeiro.AnguloDanca = 0f;
                segundo.AnguloDanca = 0f;
                DancarinoEstado esquerda = primeiro.X <= segundo.X ? primeiro : segundo;
                DancarinoEstado direita = esquerda == primeiro ? segundo : primeiro;
                float centro = (esquerda.X + direita.X) * 0.5f;
                float separacao = SeparacaoVisualEncontro(esquerda, direita);
                esquerda.XEncontro = centro - separacao;
                direita.XEncontro = centro + separacao;
            }
            else
            {
                primeiro.TempoEncontro = 0f;
                segundo.TempoEncontro = 0f;
                primeiro.DuracaoEncontro = DuracaoBrigaSegundos;
                segundo.DuracaoEncontro = primeiro.DuracaoEncontro;
                primeiro.AnguloDanca = 0f;
                segundo.AnguloDanca = 0f;

                DancarinoEstado esquerda = primeiro.X <= segundo.X ? primeiro : segundo;
                DancarinoEstado direita = esquerda == primeiro ? segundo : primeiro;
                float centro = (esquerda.X + direita.X) * 0.5f;
                float separacao = SeparacaoVisualEncontro(esquerda, direita);
                esquerda.XEncontro = centro - separacao;
                direita.XEncontro = centro + separacao;
                esquerda.X = esquerda.XEncontro;
                direita.X = direita.XEncontro;
            }
        }

        private static TipoEncontroDancarino ClassificarTipoEncontro(
            DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            if (primeiro.CategoriaCor != segundo.CategoriaCor)
                return TipoEncontroDancarino.CoresDiferentes;

            int distancia = DistanciaRgbQuadratica(primeiro.Cor, segundo.Cor);
            return distancia <= DistanciaCorMesmaCategoriaThreshold
                ? TipoEncontroDancarino.MesmaCor
                : TipoEncontroDancarino.TonsDiferentes;
        }

        private static int DistanciaRgbQuadratica(Color primeiro, Color segundo)
        {
            int dr = primeiro.R - segundo.R;
            int dg = primeiro.G - segundo.G;
            int db = primeiro.B - segundo.B;
            return dr * dr + dg * dg + db * db;
        }

        private static Color MisturarCor(Color origem, Color destino, float percentual)
        {
            percentual = Math.Max(0f, Math.Min(1f, percentual));
            float restante = 1f - percentual;
            int r = (int)Math.Round(origem.R * restante + destino.R * percentual,
                MidpointRounding.AwayFromZero);
            int g = (int)Math.Round(origem.G * restante + destino.G * percentual,
                MidpointRounding.AwayFromZero);
            int b = (int)Math.Round(origem.B * restante + destino.B * percentual,
                MidpointRounding.AwayFromZero);
            return Color.FromArgb(origem.A, r, g, b);
        }

        private void LiberarEncontrosInvalidosOuAfastados()
        {
            for (int i = 0; i < _dancarinos.Count; i++)
            {
                DancarinoEstado primeiro = _dancarinos[i];
                if (!primeiro.EmEncontro)
                    continue;

                DancarinoEstado segundo = EncontrarDancarino(primeiro.ParceiroId);
                if (segundo == null)
                {
                    LimparEstadoEncontro(primeiro);
                    continue;
                }

                bool terminouSemInversao = (primeiro.TipoEncontro == TipoEncontroDancarino.MesmaCor
                        || primeiro.TipoEncontro == TipoEncontroDancarino.TonsDiferentes)
                    && (segundo.TipoEncontro == TipoEncontroDancarino.MesmaCor
                        || segundo.TipoEncontro == TipoEncontroDancarino.TonsDiferentes)
                    && (primeiro.TempoEncontro >= primeiro.DuracaoEncontro
                        || segundo.TempoEncontro >= segundo.DuracaoEncontro);
                bool terminouBriga = primeiro.TipoEncontro == TipoEncontroDancarino.CoresDiferentes
                    && segundo.TipoEncontro == TipoEncontroDancarino.CoresDiferentes
                    && (primeiro.TempoEncontro >= primeiro.DuracaoEncontro
                        || segundo.TempoEncontro >= segundo.DuracaoEncontro);
                if (terminouBriga)
                {
                    FinalizarBrigaDoPar(primeiro, segundo);
                    continue;
                }

                if (terminouSemInversao
                    || !segundo.EmEncontro
                    || segundo.ParceiroId != primeiro.Id)
                {
                    if (terminouSemInversao
                        && primeiro.TipoEncontro == TipoEncontroDancarino.TonsDiferentes)
                        FinalizarEncontroTonsDiferentes(primeiro, segundo);
                    else
                        EncerrarEncontro(primeiro, segundo);
                }
            }
        }

        private DancarinoEstado EncontrarDancarino(int id)
        {
            for (int i = 0; i < _dancarinos.Count; i++)
            {
                if (_dancarinos[i].Id == id)
                    return _dancarinos[i];
            }
            return null;
        }

        private void EncerrarEncontro(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            LimparEstadoEncontro(primeiro);
            if (segundo != null)
                LimparEstadoEncontro(segundo);
        }

        private void FinalizarEncontroTonsDiferentes(
            DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            if (primeiro == null
                || segundo == null
                || !primeiro.EmEncontro
                || !segundo.EmEncontro
                || primeiro.ParceiroId != segundo.Id
                || segundo.ParceiroId != primeiro.Id
                || primeiro.TipoEncontro != TipoEncontroDancarino.TonsDiferentes
                || segundo.TipoEncontro != TipoEncontroDancarino.TonsDiferentes)
                return;

            Color corOriginalPrimeiro = primeiro.Cor;
            Color corOriginalSegundo = segundo.Cor;
            primeiro.Cor = MisturarCor(corOriginalPrimeiro, corOriginalSegundo, PercentualMisturaTons);
            segundo.Cor = MisturarCor(corOriginalSegundo, corOriginalPrimeiro, PercentualMisturaTons);
            EncerrarEncontro(primeiro, segundo);
        }

        private void FinalizarBrigaDoPar(DancarinoEstado primeiro, DancarinoEstado segundo)
        {
            if (primeiro == null
                || segundo == null
                || !primeiro.EmEncontro
                || !segundo.EmEncontro
                || primeiro.ParceiroId != segundo.Id
                || segundo.ParceiroId != primeiro.Id
                || primeiro.TipoEncontro != TipoEncontroDancarino.CoresDiferentes
                || segundo.TipoEncontro != TipoEncontroDancarino.CoresDiferentes)
                return;

            Color corOriginalPrimeiro = primeiro.Cor;
            Color corOriginalSegundo = segundo.Cor;
            primeiro.Cor = MisturarCor(corOriginalPrimeiro, corOriginalSegundo, PercentualMisturaBriga);
            segundo.Cor = MisturarCor(corOriginalSegundo, corOriginalPrimeiro, PercentualMisturaBriga);
            primeiro.Direcao *= -1;
            segundo.Direcao *= -1;
            EncerrarEncontro(primeiro, segundo);
        }

        private static void LimparEstadoEncontro(DancarinoEstado estado)
        {
            estado.EmEncontro = false;
            estado.ParceiroId = -1;
            estado.TipoEncontro = TipoEncontroDancarino.Nenhum;
            estado.CooldownEncontro = CooldownEncontroSegundos;
            estado.TempoEncontro = 0f;
            estado.DuracaoEncontro = 0f;
            estado.AnguloDanca = 0f;
        }

        private void RemoverDancarinoEReferencia(int indice)
        {
            DancarinoEstado removido = _dancarinos[indice];
            for (int i = 0; i < _dancarinos.Count; i++)
            {
                if (_dancarinos[i].ParceiroId == removido.Id)
                    LimparEstadoEncontro(_dancarinos[i]);
            }
            _dancarinos.RemoveAt(indice);
        }

        private void AtualizarIntensidadeGlobal(float dt)
        {
            float media = 0f;
            if (_perfilEnergia.Length > 0)
            {
                for (int i = 0; i < _perfilEnergia.Length; i++)
                    media += _perfilEnergia[i];
                media /= _perfilEnergia.Length;
            }
            media = Math.Max(0f, Math.Min(1f, media));
            float intensidadeAlvo = (float)Math.Pow(media, 0.65d);
            float taxa = intensidadeAlvo > _intensidadeGlobalSuavizada ? 4f : 2f;
            float fator = 1f - (float)Math.Exp(-taxa * dt);
            _intensidadeGlobalSuavizada += (intensidadeAlvo - _intensidadeGlobalSuavizada) * fator;
        }

        private int PopulacaoAlvoAtual
        {
            get
            {
                int alvo = PopulacaoMinima + (int)Math.Round(_intensidadeGlobalSuavizada * (PopulacaoMaximaAlvo - PopulacaoMinima));
                return Math.Max(PopulacaoMinima, Math.Min(PopulacaoMaximaAlvo, alvo));
            }
        }

        private void AtualizarPopulacao(float dt)
        {
            _tempoDesdeUltimoNascimento += dt;
            if (_dancarinos.Count >= PopulacaoMaximaAbsoluta || _dancarinos.Count >= PopulacaoAlvoAtual)
                return;

            float intervalo = IntervaloNascimentoCalmo
                - _intensidadeGlobalSuavizada * ReducaoIntervaloPorIntensidade;
            intervalo = Math.Max(IntervaloNascimentoMinimo,
                Math.Min(IntervaloNascimentoCalmo, intervalo));
            if (_tempoDesdeUltimoNascimento < intervalo)
                return;

            DancarinoEstado estado = CriarDancarino();
            if (estado.Direcao > 0)
                estado.X = -14f * estado.Escala - _dancarinos.Count * 2f;
            else
                estado.X = ClientSize.Width + 14f * estado.Escala + _dancarinos.Count * 2f;
            estado.ChaoY = ClientSize.Height - AlturaChao;
            _dancarinos.Add(estado);
            _proximoNascePelaEsquerda = !_proximoNascePelaEsquerda;
            _tempoDesdeUltimoNascimento -= intervalo;
        }

        private void DesenharDancarino(Graphics g, DancarinoEstado estado)
        {
            float escala = estado.Escala * estado.EscalaMusical * FatorTamanhoBase;
            float energia = Math.Max(0f, Math.Min(1f, estado.EnergiaMusicalAtual));
            float intensidadePulo = Math.Max(0f, Math.Min(1f, _intensidadeGlobalSuavizada * GanhoPulo));
            float energiaPulo = Math.Max(0f, Math.Min(1f, intensidadePulo * 0.75f + energia * 0.25f));
            float energiaPuloVisual = (float)Math.Pow(energiaPulo, ExpoentePulo);
            float fatorPerna = 0.7f + energia * 0.75f;
            fatorPerna = Math.Max(0.7f, Math.Min(1.45f, fatorPerna));
            float fatorBraco = 0.75f + energia * 0.75f;
            fatorBraco = Math.Max(0.75f, Math.Min(1.5f, fatorBraco));
            float passo = (float)Math.Sin(estado.FasePasso);
            float amplitudeBalanco = 0.5f + energia * 1.0f;
            amplitudeBalanco = Math.Max(0.5f, Math.Min(1.5f, amplitudeBalanco));
            float microBalanco = (float)Math.Abs(Math.Sin(estado.FasePasso)) * amplitudeBalanco;
            float pulso = Math.Max(0f, (float)Math.Sin(estado.FasePasso));
            float amplitudePulo = energiaPuloVisual * AmplitudePuloMaxima * estado.FatorPulo;
            amplitudePulo = Math.Max(0f, Math.Min(AmplitudePuloMaxima, amplitudePulo));
            float deslocamentoPulo = -pulso * amplitudePulo;
            float chao = estado.ChaoY > 0f ? estado.ChaoY : ClientSize.Height - AlturaChao;
            float raiz = chao - microBalanco + deslocamentoPulo;
            float progressoEncontro = estado.DuracaoEncontro <= 0f
                ? 0f
                : Math.Max(0f, Math.Min(1f, estado.TempoEncontro / estado.DuracaoEncontro));
            bool encontroHibrido = estado.TipoEncontro == TipoEncontroDancarino.TonsDiferentes;
            bool estaDancando = estado.EmEncontro
                && (estado.TipoEncontro == TipoEncontroDancarino.MesmaCor
                    || (encontroHibrido && progressoEncontro >= 0.5f));
            bool estaBrigando = estado.EmEncontro
                && (estado.TipoEncontro == TipoEncontroDancarino.CoresDiferentes
                    || (encontroHibrido && progressoEncontro < 0.5f));
            float progressoDanca = encontroHibrido
                ? (progressoEncontro - 0.5f) * 2f
                : progressoEncontro;
            progressoDanca = Math.Max(0f, Math.Min(1f, progressoDanca));
            float progressoBriga = encontroHibrido
                ? progressoEncontro * 2f
                : progressoEncontro;
            progressoBriga = Math.Max(0f, Math.Min(1f, progressoBriga));
            float movimentoDanca = estaDancando
                ? (float)Math.Sin(progressoDanca * Math.PI * 2d)
                : 0f;
            float movimentoBriga = estaBrigando
                ? (float)Math.Sin(progressoBriga * Math.PI * 4d
                    + ((estado.Id % 2) == 0 ? 0d : Math.PI))
                : 0f;
            if (estaDancando)
            {
                fatorPerna = Math.Min(1.45f, fatorPerna + Math.Abs(movimentoDanca) * 0.2f);
                fatorBraco = Math.Min(1.5f, fatorBraco + Math.Abs(movimentoDanca) * 0.25f);
                raiz -= Math.Abs(movimentoDanca) * 2f;
            }
            else if (estaBrigando)
            {
                fatorPerna = Math.Min(1.45f, fatorPerna + 0.15f);
                fatorBraco = Math.Min(1.5f, fatorBraco + 0.35f);
                raiz -= Math.Abs(movimentoBriga) * 1.2f;
            }
            float cabecaY = raiz - 25f * escala;
            float raioCabeca = 3.5f * escala;
            float ombroY = raiz - 18f * escala;
            float quadrilY = raiz - 9f * escala;
            float comprimentoMembro = 6f * escala;
            float passoPerna = passo * 3.5f * fatorPerna * escala;
            float passoBraco = passo * 4f * fatorBraco * escala;
            Pen pen = ObterPen(estado.Cor);
            GraphicsState estadoGrafico = null;
            if (estaDancando)
            {
                estadoGrafico = g.Save();
                float pivoY = raiz - 12f * escala;
                float sentidoGiro = (estado.Id % 2) == 0 ? -1f : 1f;
                float anguloHorizontal = progressoDanca * (float)(Math.PI * 2d) * sentidoGiro;
                float escalaX = (float)Math.Cos(anguloHorizontal);
                if (Math.Abs(escalaX) < 0.15f)
                    escalaX = escalaX < 0f ? -0.15f : 0.15f;
                g.TranslateTransform(estado.X, pivoY);
                g.ScaleTransform(escalaX, 1f);
                g.TranslateTransform(-estado.X, -pivoY);
            }

            try
            {
                g.DrawEllipse(pen, estado.X - raioCabeca, cabecaY - raioCabeca,
                    raioCabeca * 2f, raioCabeca * 2f);
                g.DrawLine(pen, estado.X, cabecaY + raioCabeca, estado.X, quadrilY);

                if (estaBrigando)
                {
                    float golpe = Math.Max(0f, movimentoBriga);
                    float ladoParceiro = estado.Direcao > 0 ? 1f : -1f;
                    float alcanceGolpe = comprimentoMembro * (1f + golpe * 0.9f);
                    float alcanceRecuo = comprimentoMembro * (1f - golpe * 0.2f);
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X + ladoParceiro * alcanceGolpe,
                        ombroY + comprimentoMembro * 0.8f);
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X - ladoParceiro * alcanceRecuo,
                        ombroY + comprimentoMembro * 1.1f);
                }
                else
                {
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X - comprimentoMembro + passoBraco, ombroY + comprimentoMembro);
                    g.DrawLine(pen, estado.X, ombroY,
                        estado.X + comprimentoMembro - passoBraco, ombroY + comprimentoMembro);
                }

                g.DrawLine(pen, estado.X, quadrilY,
                    estado.X - comprimentoMembro + passoPerna, raiz);
                g.DrawLine(pen, estado.X, quadrilY,
                    estado.X + comprimentoMembro - passoPerna, raiz);
            }
            finally
            {
                if (estadoGrafico != null)
                    g.Restore(estadoGrafico);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (Pen pen in _pens.Values)
                    pen.Dispose();
                _titleBrush.Dispose();
            }
            base.Dispose(disposing);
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
            public bool EmEncontro;
            public int ParceiroId;
            public TipoEncontroDancarino TipoEncontro;
            public float CooldownEncontro;
            public float TempoEncontro;
            public float DuracaoEncontro;
            public float AnguloDanca;
            public float XEncontro;
        }
    }
}
