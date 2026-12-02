using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ControleFinanceiro.Apresentacao.ViewModels;
using ControleFinanceiro.Movel;
using ControleFinanceiro.Movel.Servicos;
using Microsoft.Extensions.DependencyInjection;

namespace ControleFinanceiro.Movel.Previa;

/// <summary>
/// Prévia das telas do celular no Windows. Com CF_CAPTURA (pasta), percorre as telas, salva PNGs e fecha.
/// Use sempre com CF_PASTA_DADOS apontando para uma CÓPIA do banco.
/// </summary>
internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (Environment.GetEnvironmentVariable("CF_CAPTURA") is { Length: > 0 } pasta) App.AoAbrirJanela = (j, s) => CapturarAsync(j, s, pasta);
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();

    private static async Task CapturarAsync(Window janela, ShellViewModel shell, string pasta)
    {
        Directory.CreateDirectory(pasta);

        async Task Capturar(string nome)
        {
            await Task.Delay(1500);
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                var tamanho = new PixelSize((int)janela.Bounds.Width, (int)janela.Bounds.Height);
                using var imagem = new RenderTargetBitmap(tamanho);
                imagem.Render(janela);
                imagem.Save(Path.Combine(pasta, nome + ".png"));
            });
        }

        while (shell.Iniciando) await Task.Delay(200);

        // CF_PASTA_SYNC + CF_SENHA_SYNC: entra na sincronização dessa pasta como o celular faria (sem o seletor,
        // que não dá para automatizar). Use só CÓPIAS: do banco e da pasta.
        if (Environment.GetEnvironmentVariable("CF_PASTA_SYNC") is { Length: > 0 } caminho)
        {
            var vm = App.Servicos.GetRequiredService<SincronizacaoMovelViewModel>();
            var sincronizador = App.Servicos.GetRequiredService<ControleFinanceiro.Apresentacao.Servicos.Sincronizador>();
            shell.NavegarPara<SincronizacaoMovelViewModel>();
            await Capturar("p01-escolher-pasta");

            var pastaSync = await janela.StorageProvider.TryGetFolderFromPathAsync(new Uri(Path.GetFullPath(caminho)));
            await vm.UsarPastaAsync(pastaSync!);
            vm.Senha = Environment.GetEnvironmentVariable("CF_SENHA_SYNC") ?? string.Empty;
            await Capturar("p02-pasta-escolhida");

            // Entrar (a confirmação abre sobre a tela e é respondida aqui).
            var entrar = vm.AtivarCommand.ExecuteAsync(null);
            await Task.Delay(500);
            shell.ResponderCommand.Execute("1");
            await entrar;
            await Capturar("p03-sincronizado");

            var relatorio = new System.Text.StringBuilder();
            relatorio.AppendLine($"Ativa: {sincronizador.Ativa} · {sincronizador.Situacao} · erro: {sincronizador.UltimoErro}");
            foreach (var a in vm.Aparelhos) relatorio.AppendLine($"Aparelho: {a.Aparelho.Nome} ({a.Aparelho.Plataforma}) {a.Detalhe}");

            // Um lançamento no "celular" e sincronizar de novo: tem de virar um arquivo novo na pasta.
            var lancamentos = App.Servicos.GetRequiredService<TransacoesViewModel>();
            shell.NavegarPara<TransacoesViewModel>();
            await Task.Delay(800);
            lancamentos.NovaCommand.Execute("Despesa");
            lancamentos.Editor!.Descricao = "Lançado na prévia do celular";
            lancamentos.Editor.Valor = 9.99m;
            await lancamentos.SalvarCommand.ExecuteAsync(null);
            var resultado = await sincronizador.SincronizarAsync(manual: true);
            relatorio.AppendLine($"Segunda sincronização: {resultado}");
            shell.NavegarPara<SincronizacaoMovelViewModel>();
            await Capturar("p04-depois-de-lancar");

            await File.WriteAllTextAsync(Path.Combine(pasta, "relatorio-pasta.txt"), relatorio.ToString());
            janela.Close();
            return;
        }

        // CF_ROTEIRO=novidades: só as telas novas (relatório, importação, revisão das lançadas sozinhas).
        if (Environment.GetEnvironmentVariable("CF_ROTEIRO") == "novidades")
        {
            await CapturarNovidadesAsync(janela, shell, Capturar);
            janela.Close();
            return;
        }

        await Capturar("m01-inicio");

        // Rola o Dashboard até o fim para ver os outros cartões.
        if (janela.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } rolagem)
        {
            rolagem.Offset = new Vector(0, 700);
            await Capturar("m02-inicio-rolado");
            rolagem.Offset = new Vector(0, 99999);
            await Capturar("m03-inicio-fim");
        }

        var transacoes = App.Servicos.GetRequiredService<TransacoesViewModel>();
        shell.NavegarPara<TransacoesViewModel>();
        await Capturar("m04-transacoes");

        transacoes.NovaCommand.Execute("Despesa");
        await Capturar("m05-nova-despesa");
        transacoes.CancelarCommand.Execute(null);

        if (transacoes.Lista.FirstOrDefault(t => !t.EhTransferencia && !t.EhPagamentoFatura) is { } existente)
        {
            await transacoes.EditarCommand.ExecuteAsync(existente);
            await Capturar("m06-editar");
            transacoes.CancelarCommand.Execute(null);
        }

        transacoes.TipoFiltro = "Despesas";
        await Capturar("m07-filtro-despesas");

        shell.Aviso("Exemplo de aviso rápido na parte de baixo da tela.", "Aviso");
        await Capturar("m08-aviso");

        _ = App.Servicos.GetRequiredService<ControleFinanceiro.Apresentacao.Servicos.IDialogos>()
            .ConfirmarAsync("Excluir transação", "Excluir \"Mercado\"? Esta ação não pode ser desfeita.", "Excluir", destrutivo: true);
        await Capturar("m09-confirmacao");
        shell.ResponderCommand.Execute("0");

        // Contas e Cartões
        var contas = App.Servicos.GetRequiredService<ContasViewModel>();
        shell.NavegarPara<ContasViewModel>();
        await Capturar("c01-contas");
        if (contas.Contas.FirstOrDefault() is { } conta)
        {
            contas.EditarCommand.Execute(conta);
            await Capturar("c02-editar-conta");
            contas.CancelarCommand.Execute(null);
        }

        var cartoes = App.Servicos.GetRequiredService<CartoesViewModel>();
        shell.NavegarPara<CartoesViewModel>();
        await Capturar("c03-cartoes");
        if (janela.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Extent.Height > s.Viewport.Height) is { } rolagemCartoes)
        {
            rolagemCartoes.Offset = new Vector(0, 99999);
            await Capturar("c04-cartoes-lancamentos");
        }
        if (cartoes.TemFaturaAnterior)
        {
            cartoes.FaturaAnteriorCommand.Execute(null);
            await Capturar("c05-fatura-anterior");
        }
        if (cartoes.Faturas.FirstOrDefault(f => f is { Paga: false, Total: > 0 }) is { } aberta)
        {
            cartoes.FaturaSelecionada = aberta;
            cartoes.IniciarPagamentoCommand.Execute(null);
            await Capturar("c06-pagar-fatura");
            cartoes.CancelarPagamentoCommand.Execute(null);
        }
        if (cartoes.Selecionado is { } cartao)
        {
            cartoes.EditarCommand.Execute(cartao);
            await Capturar("c07-editar-cartao");
            cartoes.CancelarCommand.Execute(null);

            // Transferências: o atalho do cartão abre Transações com "para o cartão" preenchido.
            cartoes.TransferirParaCartaoCommand.Execute(null);
            await Capturar("t01-transferir-para-cartao");
            if (transacoes.EditorTransferencia is { } paraCartao)
            {
                paraCartao.AumentarLimite = true;
                await Capturar("t02-aumentar-limite");
            }
            transacoes.CancelarTransferenciaCommand.Execute(null);
        }

        shell.NavegarPara<TransacoesViewModel>();
        await Capturar("t03-transacoes-botoes");
        transacoes.NovaTransferenciaCommand.Execute(null);
        if (transacoes.EditorTransferencia is { } entreContas) entreContas.Valor = 100m;
        await Capturar("t04-entre-contas");
        transacoes.CancelarTransferenciaCommand.Execute(null);

        // Aba "Mais": Orçamentos e Gráficos
        shell.NavegarPara<MaisViewModel>();
        await Capturar("g01-mais");
        var orcamentos = App.Servicos.GetRequiredService<OrcamentosViewModel>();
        shell.NavegarPara<OrcamentosViewModel>();
        await Capturar("g02-orcamentos");
        if (orcamentos.Lista.FirstOrDefault() is { } linha) orcamentos.EditarCommand.Execute(linha);
        else orcamentos.NovoCommand.Execute(null);
        await Capturar("g03-editar-orcamento");
        if (orcamentos.Lista.Count == 0 && orcamentos.Editor is { } novoOrcamento)
        {
            // Só na CÓPIA do banco: dois orçamentos para ver a lista (um dentro, um estourado).
            novoOrcamento.Categoria = novoOrcamento.Categorias.FirstOrDefault();
            novoOrcamento.ValorMensal = 2000m;
            await orcamentos.SalvarCommand.ExecuteAsync(null);
            orcamentos.NovoCommand.Execute(null);
            if (orcamentos.Editor is { } segundo)
            {
                segundo.Categoria = segundo.Categorias.Skip(1).FirstOrDefault();
                segundo.ValorMensal = 10m;
                await orcamentos.SalvarCommand.ExecuteAsync(null);
            }
            orcamentos.MesAnteriorCommand.Execute(null);
            await Capturar("g03b-orcamentos-com-dados");
        }
        orcamentos.CancelarCommand.Execute(null);

        var graficos = App.Servicos.GetRequiredService<GraficosViewModel>();
        shell.NavegarPara<GraficosViewModel>();
        await Capturar("g04-graficos");
        if (janela.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Extent.Height > s.Viewport.Height) is { } rolagemGraficos)
        {
            rolagemGraficos.Offset = new Vector(0, 99999);
            await Capturar("g05-graficos-fim");
            rolagemGraficos.Offset = new Vector(0, 0);
        }
        graficos.UltimosMesesCommand.Execute("12");
        await Capturar("g06-graficos-12-meses");

        // Recorrentes
        var recorrencias = App.Servicos.GetRequiredService<RecorrenciasViewModel>();
        shell.NavegarPara<RecorrenciasViewModel>();
        await Capturar("r01-recorrentes");
        if (recorrencias.Lista.FirstOrDefault() is { } recorrente) recorrencias.EditarCommand.Execute(recorrente);
        else recorrencias.NovaCommand.Execute("Despesa");
        await Capturar("r02-editar-recorrente");
        recorrencias.CancelarCommand.Execute(null);
        await recorrencias.BuscarSugestoesCommand.ExecuteAsync(null);
        await Capturar("r03-sugestoes");
        if (recorrencias.Lista.Count == 0 && recorrencias.Sugestoes.FirstOrDefault() is { } sugestao)
        {
            // Só na CÓPIA do banco: uma recorrente criada da sugestão, para ver a lista.
            recorrencias.CriarDaSugestaoCommand.Execute(sugestao);
            await recorrencias.SalvarCommand.ExecuteAsync(null);
            recorrencias.FecharSugestoesCommand.Execute(null);
            await Capturar("r04-recorrentes-com-dados");
        }
        recorrencias.FecharSugestoesCommand.Execute(null);

        // Metas (uma de exemplo, só na CÓPIA do banco, se não houver nenhuma)
        var metas = App.Servicos.GetRequiredService<MetasViewModel>();
        shell.NavegarPara<MetasViewModel>();
        await Task.Delay(500);
        metas.NovaCommand.Execute(null);
        await Capturar("k01-nova-meta");
        if (metas.Lista.Count == 0 && metas.EmEdicao is { } meta)
        {
            meta.Nome = "Reserva de emergência";
            meta.ValorAlvo = 10000m;
            meta.ValorGuardado = 3500m;
            metas.DataAlvoEdicao = DateTime.Today.AddMonths(10);
            await metas.SalvarCommand.ExecuteAsync(null);
        }
        else metas.CancelarCommand.Execute(null);
        await Capturar("k02-metas");

        // Bloqueio (o bloqueio.json fica na pasta da CÓPIA): PIN fraco recusado, ativar, bloquear, errar e acertar.
        var configBloqueio = App.Servicos.GetRequiredService<BloqueioConfigViewModel>();
        shell.NavegarPara<BloqueioConfigViewModel>();
        await Task.Delay(300);
        configBloqueio.NovoPin = configBloqueio.ConfirmarPin = "1234";
        configBloqueio.AtivarCommand.Execute(null);
        await Capturar("b01-pin-fraco");
        configBloqueio.NovoPin = configBloqueio.ConfirmarPin = "2580";
        configBloqueio.AtivarCommand.Execute(null);
        await Capturar("b02-bloqueio-ativado");

        shell.Bloqueio.BloquearSeAtivo();
        await Capturar("b03-tela-bloqueio");
        foreach (var d in "1111") shell.Bloqueio.DigitoCommand.Execute(d.ToString());
        await Capturar("b04-pin-errado");
        var errosGravados = Core.Seguranca.ConfiguracaoBloqueio.Ler(App.PastaDados).Erros;
        foreach (var d in "2580") shell.Bloqueio.DigitoCommand.Execute(d.ToString());
        await File.WriteAllTextAsync(Path.Combine(pasta, "bloqueio.txt"),
            $"Erros gravados depois do PIN errado: {errosGravados}\nDesbloqueou com o PIN certo: {!shell.Bloqueio.Bloqueado}\n" +
            $"Erros gravados depois de acertar: {Core.Seguranca.ConfiguracaoBloqueio.Ler(App.PastaDados).Erros}\n");
        configBloqueio.PinAtual = "2580";
        configBloqueio.DesativarCommand.Execute(null);

        // Lembretes (lembretes.json na pasta da CÓPIA). Na prévia, a notificação aparece como aviso na janela.
        var configLembretes = App.Servicos.GetRequiredService<LembretesConfigViewModel>();
        shell.NavegarPara<LembretesConfigViewModel>();
        await Task.Delay(800);
        configLembretes.Ativos = true;
        await Capturar("l01-lembretes");
        await configLembretes.AvisarAgoraCommand.ExecuteAsync(null);
        await Capturar("l02-avisar-agora");
        var relatorioLembretes = new System.Text.StringBuilder();
        foreach (var l in configLembretes.Hoje) relatorioLembretes.AppendLine($"{l.Tipo} | {l.Chave} | {l.Titulo} | {l.Mensagem}");
        await File.WriteAllTextAsync(Path.Combine(pasta, "lembretes.txt"), relatorioLembretes.ToString());
        var chaveFatura = configLembretes.Hoje.FirstOrDefault(l => l.Chave.StartsWith("fatura:") || l.Chave.StartsWith("fechamento:"))?.Chave
                          ?? (cartoes.Cartoes.FirstOrDefault() is { } primeiro ? $"fatura:{primeiro.Cartao.Id}:{primeiro.MesFaturaAtual:yyyyMM}:hoje" : null);
        if (chaveFatura is not null)
        {
            shell.AbrirLembrete(chaveFatura);
            await Capturar("l03-lembrete-abre-fatura");
            await File.AppendAllTextAsync(Path.Combine(pasta, "lembretes.txt"),
                $"Abriu {chaveFatura}: tela {shell.PaginaAtual?.GetType().Name}, cartão {cartoes.Selecionado?.Cartao.Id}, fatura {cartoes.FaturaSelecionada?.MesReferencia:yyyyMM}\n");
        }

        // Sincronização: antes de conectar, aguardando o navegador e com a conta conectada (simulada).
        var sincronizacao = App.Servicos.GetRequiredService<SincronizacaoMovelViewModel>();
        shell.NavegarPara<SincronizacaoMovelViewModel>();
        await Capturar("m10-sincronizar");
        sincronizacao.Conectando = true;
        await Capturar("m11-aguardando-navegador");
        sincronizacao.Conectando = false;
        sincronizacao.ContaTemSincronizacao = true;
        sincronizacao.ContaConectada = new ControleFinanceiro.Core.Abstracoes.ContaGoogle("simulado", "pessoa@exemplo.com");
        await Capturar("m12-conta-conectada");
        sincronizacao.ContaTemSincronizacao = false;
        await Capturar("m13-conta-sem-sincronizacao");

        // Faixa de versão nova (simulada).
        shell.NovaVersao = new ControleFinanceiro.Core.Util.ReleaseGitHub(new Version(0, 4, 0), "v1.8.0", null,
            "ControleFinanceiro-Android-0.4.0.apk", "https://exemplo.invalid/a.apk", 1, null);
        shell.NavegarPara<DashboardViewModel>();
        await Capturar("m14-versao-nova");
        shell.NovaVersao = null;

        // Notificações dos bancos (simuladas como se o serviço do Android tivesse recebido).
        var agora = DateTime.Now;
        CaixaNotificacoes.Registrar(App.PastaDados, "com.exemplo.banco", "Banco Exemplo", "Compra aprovada",
            "Compra de R$ 25,90 APROVADA em PADARIA SAO JOSE para o cartão com final 1234.", agora.AddMinutes(-30));
        CaixaNotificacoes.Registrar(App.PastaDados, "com.exemplo.banco", "Banco Exemplo", "Pix recebido",
            "Você recebeu um Pix de R$ 150,00 de MARIA SILVA.", agora.AddMinutes(-10));
        CaixaNotificacoes.Registrar(App.PastaDados, "com.exemplo.carteira", "Carteira Exemplo", "Seu código", "Código 123456", agora);
        await Task.Delay(300);
        shell.NavegarPara<DashboardViewModel>();
        await Capturar("n01-faixa-notificacoes");
        shell.AbrirNotificacoesCommand.Execute(null);
        await Capturar("n02-lista-notificacoes");

        var pendentes = CaixaNotificacoes.Pendentes(App.PastaDados);
        await shell.LancarNotificacaoAsync(pendentes.Single(p => p.Valor == 25.90m));
        await Capturar("n03-editor-preenchido");
        var editor = App.Servicos.GetRequiredService<TransacoesViewModel>().Editor!;
        await File.WriteAllTextAsync(Path.Combine(pasta, "notificacoes.txt"),
            $"Pendentes: {pendentes.Count}\nEditor: {editor.Descricao} | {editor.Valor} | {editor.Data:dd/MM} | {editor.Tipo} | " +
            $"origem: {editor.Origem?.Nome} | categoria: {editor.Categoria?.Nome}\n");
        await App.Servicos.GetRequiredService<TransacoesViewModel>().SalvarCommand.ExecuteAsync(null);
        await Task.Delay(500);
        await File.AppendAllTextAsync(Path.Combine(pasta, "notificacoes.txt"),
            $"Depois de salvar: {CaixaNotificacoes.Pendentes(App.PastaDados).Count} pendente(s)\n");
        await Capturar("n04-depois-de-lancar");

        // Banco confiável: a próxima compra é lançada sozinha (como faria o serviço do Android) e depois desfeita.
        CaixaNotificacoes.DefinirConfiavel(App.PastaDados, "com.exemplo.banco", true);
        var automatica = CaixaNotificacoes.Registrar(App.PastaDados, "com.exemplo.banco", "Banco Exemplo", "Compra aprovada",
            "Compra de R$ 42,00 aprovada em MERCADO BOM PRECO.", DateTime.Now);
        var lancou = automatica is not null && await LancadorNotificacoes.TentarAsync(App.Servicos, App.PastaDados, automatica);
        var lancada = CaixaNotificacoes.LancadasAutomaticamente(App.PastaDados).FirstOrDefault();
        await File.AppendAllTextAsync(Path.Combine(pasta, "notificacoes.txt"),
            $"Automática: lançou={lancou} | transação={lancada?.TransacaoId} | pendentes={CaixaNotificacoes.Pendentes(App.PastaDados).Count}\n");
        shell.AbrirNotificacoesCommand.Execute(null);
        await Capturar("n05-lancada-sozinha");
        if (janela.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.Extent.Height > s.Viewport.Height) is { } rolagemNotificacoes)
        {
            rolagemNotificacoes.Offset = new Vector(0, 99999);
            await Capturar("n06-bancos-confiaveis");
        }

        var telaNotificacoes = App.Servicos.GetRequiredService<NotificacoesBancosViewModel>();
        if (telaNotificacoes.Automaticas.FirstOrDefault() is { } paraDesfazer)
        {
            var desfazendo = telaNotificacoes.DesfazerCommand.ExecuteAsync(paraDesfazer);
            await Task.Delay(500);
            shell.ResponderCommand.Execute("1");
            await desfazendo;
            await File.AppendAllTextAsync(Path.Combine(pasta, "notificacoes.txt"),
                $"Depois de desfazer: automáticas={CaixaNotificacoes.LancadasAutomaticamente(App.PastaDados).Count} | pendentes={CaixaNotificacoes.Pendentes(App.PastaDados).Count}\n");
            await Capturar("n07-desfeita");
        }

        // Empréstimos e Categorias
        shell.NavegarPara<EmprestimosViewModel>();
        await Capturar("e01-emprestimos");
        App.Servicos.GetRequiredService<EmprestimosViewModel>().NovoCommand.Execute("EuDevo");
        await Capturar("e02-novo-emprestimo");
        App.Servicos.GetRequiredService<EmprestimosViewModel>().CancelarCommand.Execute(null);
        var categorias = App.Servicos.GetRequiredService<CategoriasViewModel>();
        shell.NavegarPara<CategoriasViewModel>();
        await Capturar("e03-categorias");
        if ((categorias.Despesas.FirstOrDefault(c => c.Subcategorias.Count > 0) ?? categorias.Despesas.FirstOrDefault()) is { } categoria)
        {
            categorias.EditarCommand.Execute(categoria);
            await Capturar("e04-editar-categoria");
            categorias.CancelarCommand.Execute(null);
        }

        // Atalho "Nova despesa" (como se tocado no ícone)
        await shell.AbrirAtalhoAsync("Despesa");
        await Capturar("a01-atalho-nova-despesa");
        App.Servicos.GetRequiredService<TransacoesViewModel>().CancelarCommand.Execute(null);

        // Tema escuro (aparencia.json na pasta da CÓPIA)
        var aparencia = App.Servicos.GetRequiredService<AparenciaViewModel>();
        shell.NavegarPara<AparenciaViewModel>();
        await Task.Delay(300);
        aparencia.Tema = "Escuro";
        await Capturar("d01-aparencia-escuro");
        shell.NavegarPara<DashboardViewModel>();
        await Capturar("d02-inicio-escuro");
        shell.NavegarPara<TransacoesViewModel>();
        await Capturar("d03-transacoes-escuro");
        shell.NavegarPara<CartoesViewModel>();
        await Capturar("d04-cartoes-escuro");
        shell.NavegarPara<GraficosViewModel>();
        await Capturar("d05-graficos-escuro");
        shell.NavegarPara<MaisViewModel>();
        await Capturar("d06-mais-escuro");
        aparencia.Tema = "Sistema";

        janela.Close();
    }

    /// <summary>Telas novas. CF_EXTRATO (opcional): um OFX/PDF de teste para a prévia e a conferência da importação.</summary>
    private static async Task CapturarNovidadesAsync(Window janela, ShellViewModel shell, Func<string, Task> capturar)
    {
        ScrollViewer? Rolagem() => janela.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.IsEffectivelyVisible && s.Extent.Height > s.Viewport.Height);

        shell.NavegarPara<MaisViewModel>();
        await capturar("n01-mais");

        var relatorio = App.Servicos.GetRequiredService<RelatorioMesViewModel>();
        shell.NavegarPara<RelatorioMesViewModel>();
        await capturar("n02-relatorio");
        if (Rolagem() is { } r1)
        {
            r1.Offset = new Vector(0, 99999);
            await capturar("n03-relatorio-fim");
        }

        await relatorio.MesAnteriorCommand.ExecuteAsync(null);
        await capturar("n04-relatorio-mes-anterior");

        var importacoes = App.Servicos.GetRequiredService<ImportacoesViewModel>();
        shell.NavegarPara<ImportacoesViewModel>();
        await capturar("n05-importar");
        if (Environment.GetEnvironmentVariable("CF_EXTRATO") is { Length: > 0 } extrato)
        {
            await importacoes.AbrirArquivoAsync(extrato);
            await capturar("n06-importar-previa");
            await importacoes.IniciarConferenciaCommand.ExecuteAsync(null);
            await capturar("n07-importar-conferencia");
            if (Rolagem() is { } r2)
            {
                r2.Offset = new Vector(0, 400);
                await capturar("n08-importar-conferencia-rolada");
            }

            importacoes.VoltarAoHistoricoCommand.Execute(null);
            await capturar("n09-importar-historico");
        }

        // Revisão: a última transação vira uma "lançada sozinha" de mentira (na CÓPIA da pasta de dados).
        var lista = await App.Servicos.GetRequiredService<ControleFinanceiro.Core.Abstracoes.ITransacaoService>().ListarRecentesAsync(1);
        if (lista.FirstOrDefault() is { } transacao &&
            CaixaNotificacoes.Registrar(App.PastaDados, "com.exemplo.banco", "Banco Exemplo", "Compra aprovada",
                $"Compra de {transacao.Valor:C} aprovada em PADARIA EXEMPLO", DateTime.Now) is { } nova)
        {
            CaixaNotificacoes.MarcarAutomatica(App.PastaDados, nova.Chave, transacao.Id);
            shell.NavegarPara<DashboardViewModel>();
            await capturar("n10-faixa-revisar");
            shell.NavegarPara<NotificacoesBancosViewModel>();
            await Task.Delay(800);
            var notificacoes = App.Servicos.GetRequiredService<NotificacoesBancosViewModel>();
            if (notificacoes.ParaRevisar.FirstOrDefault() is { } item) item.Aprender = true;
            if (Rolagem() is { } r3) r3.Offset = new Vector(0, 520);
            await capturar("n11-revisar");
        }
    }
}
