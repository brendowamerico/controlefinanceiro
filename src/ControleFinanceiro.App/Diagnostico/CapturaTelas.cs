#if DEBUG
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ControleFinanceiro.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.App.Diagnostico;

/// <summary>
/// Apenas em Debug: percorre as telas e salva capturas PNG (variável CF_CAPTURA = pasta de saída).
/// Com CF_CAPTURA_PDF, executa também o fluxo completo de importação e aprovação do extrato.
/// Usado para validar o layout e o fluxo sem interação manual.
/// </summary>
internal static class CapturaTelas
{
    public static async Task ExecutarAsync(Window janela, IServiceProvider servicos, string pasta, string? pdf)
    {
        Directory.CreateDirectory(pasta);
        var main = servicos.GetRequiredService<MainViewModel>();
        var mesExtrato = new DateOnly(2026, 1, 1);

        async Task Capturar(string nome)
        {
            await Task.Delay(1800);
            Salvar(janela, Path.Combine(pasta, nome + ".png"));
        }

        // CF_CAPTURA_SYNC: só a tela de Sincronização, criando uma sincronização numa pasta dentro da pasta de captura.
        if (Environment.GetEnvironmentVariable("CF_CAPTURA_SYNC") is { Length: > 0 })
        {
            var nuvem = Path.Combine(pasta, "nuvem");
            Directory.CreateDirectory(nuvem);
            var sync = servicos.GetRequiredService<SincronizacaoViewModel>();
            main.NavegarPara<SincronizacaoViewModel>();
            await Capturar("s1-sync-inicial");

            sync.UsarPasta = true;
            sync.PastaEscolhida = nuvem;
            sync.NomeAparelho = "PC de teste";
            sync.Senha = "senha-teste";
            sync.ConfirmacaoSenha = "senha-teste";
            await Capturar("s2-sync-criar");

            await sync.AtivarCommand.ExecuteAsync(null);
            await Capturar("s3-sync-ativa");

            await sync.SincronizarAgoraCommand.ExecuteAsync(null);
            await Task.Delay(300);
            await Capturar("s4-sync-agora");

            main.NavegarPara<DashboardViewModel>();
            await Capturar("s5-dashboard-rodape");
            App.Sair();
            return;
        }

        if (pdf is not null)
        {
            main.NavegarPara<ImportacoesViewModel>();
            var importacoes = servicos.GetRequiredService<ImportacoesViewModel>();
            await importacoes.AbrirArquivoAsync(pdf);
            await Capturar("01-importacao-previa");

            await importacoes.IniciarConferenciaCommand.ExecuteAsync(null);
            await Capturar("02-importacao-conferencia");

            // Ignora o primeiro lançamento e aprova todos os demais.
            importacoes.Itens[0].Selecionado = true;
            await importacoes.IgnorarSelecionadosCommand.ExecuteAsync(null);
            importacoes.SelecionarTodosCommand.Execute(null);
            await importacoes.AprovarSelecionadosCommand.ExecuteAsync(null);
            importacoes.FiltroStatus = "Todos";
            await Capturar("03-importacao-aprovada");

            // Aprovados continuam selecionáveis (para voltar a pendente). Só marca; não executa, pois pediria confirmação.
            importacoes.FiltroStatus = "Aprovados";
            importacoes.Itens.First(i => i.Status == Core.Enums.StatusItemImportacao.Aprovado).Selecionado = true;
            await Capturar("03b-importacao-aprovados-selecao");
            importacoes.FiltroStatus = "Todos";

            await importacoes.VoltarAoHistoricoCommand.ExecuteAsync(null);
            await Capturar("04-importacao-historico");

            servicos.GetRequiredService<DashboardViewModel>().Mes = mesExtrato;
            servicos.GetRequiredService<TransacoesViewModel>().Mes = mesExtrato;
            servicos.GetRequiredService<GraficosViewModel>().DefinirPeriodo(mesExtrato.AddMonths(-1), mesExtrato.AddMonths(2));
        }

        // Fatura de cartão (CF_CAPTURA_FATURA): prévia, conferência, aprovação e a fatura na tela de Cartões.
        if (Environment.GetEnvironmentVariable("CF_CAPTURA_FATURA") is { Length: > 0 } fatura && File.Exists(fatura))
        {
            main.NavegarPara<ImportacoesViewModel>();
            var importacoes = servicos.GetRequiredService<ImportacoesViewModel>();
            await importacoes.AbrirArquivoAsync(fatura);
            await Capturar("40-fatura-previa");

            await importacoes.IniciarConferenciaCommand.ExecuteAsync(null);
            importacoes.FiltroStatus = "Todos";
            await Capturar("41-fatura-conferencia");

            importacoes.FiltroStatus = "Pendentes";
            importacoes.SelecionarTodosCommand.Execute(null);
            await importacoes.AprovarSelecionadosCommand.ExecuteAsync(null);
            importacoes.FiltroStatus = "Todos";
            await Capturar("42-fatura-aprovada");

            var cartaoId = importacoes.Importacao?.CartaoCreditoId;
            var mesFatura = importacoes.Importacao?.MesFatura;
            await importacoes.VoltarAoHistoricoCommand.ExecuteAsync(null);
            await Capturar("43-fatura-historico");

            if (cartaoId is { } id)
            {
                var cartoesFatura = servicos.GetRequiredService<CartoesViewModel>();
                cartoesFatura.AbrirAoCarregar(id, mesFatura);
                main.NavegarPara<CartoesViewModel>();
                await Capturar("44-fatura-no-cartao");
                cartoesFatura.EditarCommand.Execute(cartoesFatura.Cartoes.FirstOrDefault(c => c.Cartao.Id == id));
                await Capturar("45-editor-cartao-final");
                cartoesFatura.CancelarCommand.Execute(null);
            }
        }

        main.NavegarPara<DashboardViewModel>();
        await Capturar("10-dashboard");
        main.NavegarPara<ContasViewModel>();
        await Capturar("11-contas");
        main.NavegarPara<TransacoesViewModel>();
        await Capturar("12-transacoes");
        main.NavegarPara<CartoesViewModel>();
        await Capturar("13-cartoes");
        main.NavegarPara<GraficosViewModel>();
        await Capturar("14-graficos");
        main.NavegarPara<CategoriasViewModel>();
        await Capturar("15-categorias");
        main.NavegarPara<BackupViewModel>();
        await Capturar("16-backup");
        main.NavegarPara<LembretesViewModel>();
        await Capturar("16b-lembretes");

        // Empréstimos (dados fictícios, só na cópia): um que eu devo, com juros, e um que me devem, com parcela atrasada.
        var emprestimos = servicos.GetRequiredService<EmprestimosViewModel>();
        main.NavegarPara<EmprestimosViewModel>();
        await Task.Delay(800);
        emprestimos.NovoCommand.Execute("EuDevo");
        if (emprestimos.Editor is { } devo)
        {
            devo.Descricao = "Empréstimo do banco";
            devo.Pessoa = "Banco Exemplo";
            devo.ValorEmprestado = 1000m;
            devo.Parcelas = 10;
            devo.ValorParcela = 120m;
            devo.Data = DateTime.Today.AddMonths(-2);
            devo.PrimeiroVencimento = DateTime.Today.AddMonths(-1);
            devo.RegistrarMovimentoInicial = false;
            await Capturar("17a-editor-emprestimo");
            await emprestimos.SalvarCommand.ExecuteAsync(null);
        }

        emprestimos.NovoCommand.Execute("MeDevem");
        if (emprestimos.Editor is { } medevem)
        {
            medevem.Descricao = "Empréstimo para amigo";
            medevem.Pessoa = "Amigo Exemplo";
            medevem.ValorEmprestado = 300m;
            medevem.Parcelas = 3;
            medevem.Data = DateTime.Today.AddDays(-40);
            medevem.PrimeiroVencimento = DateTime.Today.AddDays(-10);
            medevem.RegistrarMovimentoInicial = false;
            await emprestimos.SalvarCommand.ExecuteAsync(null);
        }

        await Capturar("17b-emprestimos");
        main.NavegarPara<LembretesViewModel>();
        await Capturar("17c-lembretes-cobranca");

        main.NavegarPara<RecorrenciasViewModel>();
        await Capturar("17-recorrentes");

        // Editor de recorrente com a janela maximizada.
        var recorrentes = servicos.GetRequiredService<RecorrenciasViewModel>();
        recorrentes.NovaCommand.Execute("Despesa");
        await Capturar("18-editor-recorrente-nova");
        recorrentes.EditarCommand.Execute(recorrentes.Lista.FirstOrDefault(l => l.Recorrencia.ValorVariavel) ?? recorrentes.Lista.FirstOrDefault());
        await Capturar("19-editor-recorrente-existente");
        recorrentes.CancelarCommand.Execute(null);

        var orcamentos = servicos.GetRequiredService<OrcamentosViewModel>();
        main.NavegarPara<OrcamentosViewModel>();
        await Capturar("30-orcamentos");
        orcamentos.EditarCommand.Execute(orcamentos.Lista.FirstOrDefault());
        if (orcamentos.Editor is null) orcamentos.NovoCommand.Execute(null);
        await Capturar("31-editor-orcamento");
        orcamentos.CancelarCommand.Execute(null);

        var metas = servicos.GetRequiredService<MetasViewModel>();
        main.NavegarPara<MetasViewModel>();
        await Capturar("32-metas");
        metas.NovaCommand.Execute(null);
        await Capturar("33-editor-meta");
        metas.CancelarCommand.Execute(null);

        var regras = servicos.GetRequiredService<RegrasViewModel>();
        main.NavegarPara<RegrasViewModel>();
        await Capturar("34-regras");
        regras.NovaCommand.Execute(null);
        await Capturar("35-editor-regra");
        regras.CancelarCommand.Execute(null);

        main.NavegarPara<RecorrenciasViewModel>();
        await Task.Delay(800);
        await recorrentes.BuscarSugestoesCommand.ExecuteAsync(null);
        await Capturar("36-recorrentes-sugestoes");
        recorrentes.FecharSugestoesCommand.Execute(null);

        // Divisão de uma transação (só abre o painel; não grava).
        var transacoesDivisao = servicos.GetRequiredService<TransacoesViewModel>();
        main.NavegarPara<TransacoesViewModel>();
        await Task.Delay(1200);
        transacoesDivisao.EditarCommand.Execute(transacoesDivisao.Lista.FirstOrDefault(t => t.CategoriaId != null && !t.EhPagamentoFatura));
        await transacoesDivisao.AbrirDivisaoCommand.ExecuteAsync(null);
        await Capturar("37-divisao");
        transacoesDivisao.CancelarDivisaoCommand.Execute(null);

        // Transferência: entre contas, para o cartão (abater a fatura e aumentar o limite) e o resultado de um aumento de limite.
        main.NavegarPara<TransacoesViewModel>();
        await Task.Delay(1000);
        transacoesDivisao.NovaTransferenciaCommand.Execute(null);
        if (transacoesDivisao.EditorTransferencia is { } transferencia)
        {
            transferencia.Valor = 50m;
            await Capturar("50-transferencia-entre-contas");
            if (transferencia.TemCartoes)
            {
                transferencia.EhParaCartao = true;
                await Capturar("51-transferencia-abater-fatura");
                transferencia.AumentarLimite = true;
                await Capturar("52-transferencia-aumentar-limite");

                var cartaoId = transferencia.Cartao?.Id;
                await transacoesDivisao.SalvarTransferenciaCommand.ExecuteAsync(null);
                await Capturar("53-transferencia-na-lista");

                // Pagamento antecipado na fatura em aberto: aparece como crédito abatido na tela de Cartões.
                transacoesDivisao.NovaTransferenciaCommand.Execute(null);
                if (transacoesDivisao.EditorTransferencia is { } antecipado)
                {
                    antecipado.EhParaCartao = true;
                    antecipado.Valor = 10m;
                    await transacoesDivisao.SalvarTransferenciaCommand.ExecuteAsync(null);
                }

                if (cartaoId is { } idCartao)
                {
                    servicos.GetRequiredService<CartoesViewModel>().AbrirAoCarregar(idCartao, null);
                    main.NavegarPara<CartoesViewModel>();
                    await Capturar("54-cartao-limite-aumentado");
                }
            }
            else
            {
                transacoesDivisao.CancelarTransferenciaCommand.Execute(null);
            }
        }

        // Parte de baixo de Gráficos: previsão de saldo e etiquetas.
        main.NavegarPara<GraficosViewModel>();
        await Task.Delay(1500);
        RolarPagina(janela, 640);
        await Capturar("38-graficos-previsao");
        RolarPagina(janela, 0);

        // Painéis de edição numa janela baixa (como em notebooks): os botões precisam continuar visíveis.
        janela.WindowState = WindowState.Normal;
        janela.Width = 1365;
        janela.Height = 760;

        var contas = servicos.GetRequiredService<ContasViewModel>();
        main.NavegarPara<ContasViewModel>();
        await Task.Delay(800);
        contas.NovaCommand.Execute(null);
        await Capturar("20-editor-conta-nova");
        contas.EditarCommand.Execute(contas.Contas.FirstOrDefault());
        await Capturar("21-editor-conta-existente");
        contas.CancelarCommand.Execute(null);

        var transacoes = servicos.GetRequiredService<TransacoesViewModel>();
        main.NavegarPara<TransacoesViewModel>();
        await Task.Delay(800);
        transacoes.NovaCommand.Execute("Despesa");
        await Capturar("22-editor-transacao-nova");
        transacoes.EditarCommand.Execute(transacoes.Lista.FirstOrDefault(t => t.SubcategoriaId != null) ?? transacoes.Lista.FirstOrDefault());
        await Capturar("23-editor-transacao-existente");
        transacoes.CancelarCommand.Execute(null);

        var cartoes = servicos.GetRequiredService<CartoesViewModel>();
        main.NavegarPara<CartoesViewModel>();
        await Task.Delay(800);
        cartoes.NovoCommand.Execute(null);
        await Capturar("24-editor-cartao-novo");
        cartoes.CancelarCommand.Execute(null);

        var categorias = servicos.GetRequiredService<CategoriasViewModel>();
        main.NavegarPara<CategoriasViewModel>();
        await Task.Delay(800);
        categorias.EditarCommand.Execute(categorias.Despesas.FirstOrDefault(c => c.Nome == "Moradia") ?? categorias.Despesas.FirstOrDefault());
        await Capturar("25-editor-categoria-existente");
        categorias.CancelarCommand.Execute(null);

        // Botão pressionado em linha de lista: com o estilo corrigido não deve haver falha de associação;
        // sem ele (estilo original do WPF-UI 4.3.0) a falha deve aparecer — prova de que o teste reproduz o problema.
        main.NavegarPara<TransacoesViewModel>();
        await Task.Delay(1200);
        var relatorio = Path.Combine(pasta, "teste-botao.txt");
        try
        {
            string Testar() => TesteBotaoPressionado.BotaoEditarDaGrade(janela) is { } botao
                ? TesteBotaoPressionado.Verificar(botao)
                : "botão de linha não encontrado";

            TesteBotaoPressionado.Registrar(relatorio, "com correção", Testar());

            var correcao = Application.Current.Resources.MergedDictionaries
                .First(d => d.Source?.OriginalString.Contains("BotaoUi.xaml") == true);
            Application.Current.Resources.MergedDictionaries.Remove(correcao);
            await Task.Delay(800);
            TesteBotaoPressionado.Registrar(relatorio, "sem correção (WPF-UI 4.3.0 original)", Testar());
        }
        catch (Exception ex)
        {
            // Diagnóstico nunca deve abrir diálogos: registra e segue para o encerramento.
            TesteBotaoPressionado.Registrar(relatorio, "erro", ex.Message);
        }

        App.Sair();
    }

    /// <summary>Rola a página atual (o maior ScrollViewer com conteúdo a rolar).</summary>
    private static void RolarPagina(Window janela, double deslocamento)
    {
        static IEnumerable<DependencyObject> Descendentes(DependencyObject pai)
        {
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(pai); i++)
            {
                var filho = VisualTreeHelper.GetChild(pai, i);
                yield return filho;
                foreach (var neto in Descendentes(filho)) yield return neto;
            }
        }

        Descendentes(janela).OfType<System.Windows.Controls.ScrollViewer>()
            .Where(s => s.ScrollableHeight > 0)
            .MaxBy(s => s.ActualWidth * s.ActualHeight)
            ?.ScrollToVerticalOffset(deslocamento);
    }

    private static void Salvar(Window janela, string arquivo)
    {
        var conteudo = (FrameworkElement)janela.Content;
        var dpi = VisualTreeHelper.GetDpi(janela);
        var largura = (int)(conteudo.ActualWidth * dpi.DpiScaleX);
        var altura = (int)(conteudo.ActualHeight * dpi.DpiScaleY);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xF3, 0xF3, 0xF3)), null,
                new Rect(0, 0, conteudo.ActualWidth, conteudo.ActualHeight));
            dc.DrawRectangle(new VisualBrush(conteudo), null, new Rect(0, 0, conteudo.ActualWidth, conteudo.ActualHeight));
        }

        var bitmap = new RenderTargetBitmap(largura, altura, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(arquivo);
        encoder.Save(stream);
    }
}
#endif
