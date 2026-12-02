# Controle Financeiro

Aplicativo desktop (Windows) para controle financeiro pessoal — simples, prático e moderno.

**Funcionalidades:** Dashboard (contas a vencer, previsão de saldo, alertas) · Contas · Transações (etiquetas, divisão em categorias, exportação) · Transferências (entre contas e para o cartão) · Empréstimos e dívidas · Lançamentos recorrentes · Orçamentos · Metas · Cartões de Crédito (faturas, parcelamento, pagamento) · Gráficos (previsão, patrimônio líquido, etiquetas, exportação) · Lembretes (notificações do Windows) · Categorias · Regras automáticas · Importação de extratos e faturas de cartão (PDF e OFX) com conferência e aprovação · Backup.

## Como executar

Requisitos: Windows 10/11 e [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet run --project src/ControleFinanceiro.App
```

### Instalador

Dê dois cliques em `instalador\gerar-instalador.cmd` (a janela fica aberta no fim, com o resultado), ou no terminal:

```powershell
powershell -ExecutionPolicy Bypass -File .\instalador\gerar-instalador.ps1
```

O `-ExecutionPolicy Bypass` vale só para essa execução; sem ele, um Windows com a política `AllSigned` ou `Restricted` recusa o script e a janela fecha na hora.

Roda os testes, publica o aplicativo como um executável único (com o .NET embutido, não precisa instalar nada no computador) e gera `instalador\saida\ControleFinanceiro-Setup-<versão>.exe` com o [Inno Setup 6](https://jrsoftware.org/isdl.php). Sem o Inno Setup, o aplicativo fica pronto em `publicar\instalador\`.

- Instala na pasta do usuário, sem pedir administrador, com atalho no menu Iniciar (e na área de trabalho, se escolhido).
- **Atualizar:** rode o instalador da versão nova por cima. Os dados não são tocados; o aplicativo faz um backup antes de atualizar a estrutura do banco.
- A versão vem de `<Version>` em `src/ControleFinanceiro.App/ControleFinanceiro.App.csproj`. Opções: `-Runtime win-x86` e `-PularTestes`.

### Atualização automática (GitHub Releases)

A partir da 1.3.0, o aplicativo procura versão nova ao abrir (e pelo botão ⟳ ao lado da versão, no rodapé do menu). Havendo uma, aparece **Nova versão X → Atualizar**: ele baixa o instalador, confere o tamanho e o SHA-256 informados pelo GitHub, fecha, instala em modo silencioso e abre de novo. Os dados não são tocados (backup antes de atualizar o banco).

Para publicar uma versão:

1. Mude `<Version>` no `.csproj` (ex.: `1.4.0`) e faça o commit.
2. Crie e envie a tag com o mesmo número:

```powershell
git tag v1.4.0
```

```powershell
git push origin v1.4.0
```

O workflow `.github/workflows/release.yml` roda os testes, gera o instalador e cria a Release com ele anexado; a partir daí os aplicativos instalados oferecem a atualização. O repositório precisa ser público (a consulta é feita sem login). A verificação é desligada nas compilações de depuração e pela variável `CF_SEM_ATUALIZACAO`.

Os dados ficam em `%LOCALAPPDATA%\ControleFinanceiro\financas.db` (SQLite). Erros inesperados são registrados em `erros.log` na mesma pasta. Para usar outra pasta (ex.: testes), defina a variável `CF_PASTA_DADOS`.

### Transferências

Botão **Transferir** em Transações (ou **Transferir para o cartão** em Cartões). A saída e a entrada são lançadas na categoria interna "Transferência entre Contas": mudam os saldos, mas não contam como receita nem despesa. O painel mostra, antes de salvar, o que vai acontecer.

- **Entre contas:** sai de uma conta e entra na outra (ex.: deixar saldo na conta que paga as contas). Pode ficar *agendada* (pendente).
- **Para o cartão → Abater a fatura:** pagamento antecipado. O valor sai da conta e entra como crédito na fatura escolhida: diminui o valor a pagar e libera limite. O limite total não muda.
- **Para o cartão → Aumentar o limite:** limite garantido (como no PagBank). O valor sai da conta e fica como garantia; o limite total do cartão sobe no mesmo valor. O dinheiro em garantia continua contando no patrimônio.
- **Do cartão (resgate):** a garantia volta para a conta e o limite total desce.
- Em **Cartões**, o cartão mostra quanto do limite é garantia ("🔒 Limite garantido"), e a fatura mostra "Compras − créditos" quando há estornos ou pagamentos antecipados abatidos (também no valor a pagar, ao pagar a fatura).
- Editar ou excluir a saída ou a entrada altera a transferência inteira (o limite do cartão volta ao que era ao excluir). Na importação do extrato, a transferência já lançada é conciliada em vez de duplicada.

### Lançamentos recorrentes

Na tela **Recorrentes** ficam aluguel, salário, assinaturas e outras contas fixas (semanal, quinzenal, mensal, bimestral, trimestral, semestral ou anual, com data final opcional).

- **Em conta:** os lançamentos são criados como *pendentes* até o fim do mês seguinte. Entram no saldo previsto e, na importação do extrato, são conciliados em vez de duplicados. Com **valor variável** (energia, água), a conciliação usa a categoria e o lançamento fica com o valor do extrato.
- **No cartão:** a compra é lançada já efetivada no dia da cobrança, na fatura correspondente.
- Os lançamentos são gerados ao abrir o aplicativo e ao salvar. Uma ocorrência excluída não volta.
- Editar, pausar ou excluir refaz ou remove só os lançamentos pendentes de hoje em diante; o que já foi confirmado e o histórico não mudam.

### Orçamentos

Na tela **Orçamentos** você define um limite mensal para uma categoria de despesa (somando todas as subcategorias) ou para uma subcategoria específica; dá para ter os dois. O limite vale para todos os meses.

- O gasto segue a regra dos gráficos: pela data da compra (inclusive no cartão), sem pagamentos de fatura e sem movimentações internas. Os pendentes do mês aparecem à parte.
- **Atenção** a partir de 80% do limite, ou quando o gasto mais os pendentes passa do limite; **Estourado** quando o gasto passa do limite. O Dashboard mostra esses orçamentos no topo.
- Ao criar, o editor mostra a média dos últimos 3 meses da categoria como referência.

### Planejamento

- **Contas a vencer** (Dashboard): pendentes em conta e faturas em aberto dos próximos 7 dias, incluindo as atrasadas, com botão para marcar como pago ou abrir a fatura.
- **Previsão de saldo** (Dashboard e Gráficos): parte do saldo atual das contas e soma os pendentes, as próximas ocorrências dos recorrentes e as faturas em aberto (inclusive parcelas futuras) no vencimento. Mostra o saldo no fim de cada mês, o menor saldo do caminho e avisa se ele ficar negativo. Faturas vencidas há mais de 45 dias são consideradas pagas por fora do aplicativo.
- **Patrimônio líquido** (Gráficos): saldo das contas menos o que se deve nos cartões, no fim de cada mês.
- **Metas:** valor e prazo opcional; o progresso vem do saldo de uma conta vinculada (poupança, investimento) ou do valor guardado informado. Mostra quanto guardar por mês até o prazo.
- **Sugestões de recorrentes** (Recorrentes → Sugestões): cobranças que aparecem uma vez por mês em pelo menos 3 dos últimos 6 meses e ainda não são recorrentes.

### Organização dos lançamentos

- **Regras automáticas** (tela Regras): "se a descrição contém X", define a categoria/subcategoria e/ou troca a descrição. Valem na importação (com prioridade sobre as palavras-chave das categorias) e podem ser aplicadas às transações já lançadas. Para marcar como movimentação interna, escolha uma categoria interna.
- **Etiquetas:** texto livre por transação ("viagem 2026, reforma") para somar gastos de várias categorias; a busca de Transações encontra pela etiqueta e Gráficos mostra o total por etiqueta.
- **Dividir em categorias** (editor da transação): reparte o valor entre várias categorias. A primeira parte fica com o que sobrar, então a soma sempre bate com o banco; as partes acompanham data, conta e situação da principal. Excluir uma parte devolve o valor à principal; "Juntar" desfaz a divisão.
- **Exportação CSV** (Transações e Gráficos): planilha que o Excel em português abre direto (";", vírgula decimal, UTF-8).

### Empréstimos e dívidas

Na tela **Empréstimos**: o que você deve (empréstimo, financiamento, dívida) e o que te devem (dinheiro que você emprestou).

- Informe o valor emprestado, as parcelas, o valor da parcela e o 1º vencimento. O editor mostra o total, os juros e a taxa mensal aproximada.
- As parcelas viram transações **pendentes** na conta: aparecem em contas a vencer, lembretes, previsão de saldo e são conciliadas com o extrato.
- Em cada parcela, a devolução do valor emprestado é movimentação interna e os **juros** ficam numa parte separada: despesa ("Juros de Empréstimos") quando você deve, receita ("Juros Recebidos") quando te devem.
- Opcionalmente lança a entrada (ou saída) do dinheiro emprestado na conta, e aceita parcelas já pagas antes do cadastro.
- **Pagar / Receber parcela** marca a próxima como paga hoje; parcela de quem te deve que vence ou atrasa vira lembrete de cobrança.
- O que falta devolver conta como dívida no patrimônio; o que falta receber, como patrimônio.
- Editar refaz só as parcelas pendentes; excluir remove as pendentes e mantém as pagas no histórico.

### Lembretes

Notificações do Windows (no canto da tela) e a tela **Lembretes**, com o que está pendente agora:

- **Contas e faturas a vencer:** avisa ao entrar no prazo (3 dias antes, ajustável) e de novo no dia do vencimento; atrasadas, uma vez por dia.
- **Fatura fechando:** 2 dias antes do fechamento, com o total até agora.
- **Orçamentos:** perto do limite (80%) ou estourado.
- **Extrato/fatura para importar:** a partir do dia 5 (ajustável), para as contas e cartões que você já importa, quando falta o do mês anterior.

Cada aviso aparece uma vez (as notificações enviadas ficam em `lembretes-enviados.json`); clicar nele abre a tela Lembretes. O aplicativo verifica ao abrir e a cada 30 minutos.

- **Bandeja:** fechar a janela deixa o aplicativo perto do relógio (desligável), para os lembretes continuarem; sair pelo botão direito no ícone → Sair.
- **Abrir com o Windows** (opcional): abre só o ícone na bandeja. Abrir o aplicativo de novo traz para a frente o que já está aberto (uma instância por pasta de dados).
- As preferências ficam em `configuracoes.json`, na pasta de dados.

### Backup

Os backups ficam em `%LOCALAPPDATA%\ControleFinanceiro\backups` e são gerenciados na tela **Backup**:

- **Diário:** ao abrir o aplicativo, se ainda não houver backup no dia (mantidos os 10 mais recentes).
- **Antes de atualização:** antes de aplicar migrações num banco existente (mantidos 5). Se o backup falhar, o banco não é alterado.
- **Antes de restaurar:** os dados atuais são guardados antes de qualquer restauração (mantidos 5).
- **Manual:** botão "Fazer backup agora"; nunca é apagado automaticamente.

"Salvar cópia em..." grava uma cópia em outro lugar (pendrive, pasta da nuvem). A restauração aceita um backup da lista ou qualquer arquivo salvo, confere a integridade e se o arquivo é deste aplicativo, e atualiza a estrutura se ele for de uma versão anterior.

### Sincronização entre aparelhos

Os mesmos dados no computador e no celular. Tela **Sincronização**, de duas formas:

- **Pasta** (computador e celular): uma pasta compartilhada no **Google Drive** — no computador, pelo Google Drive para computador (ex.: `G:\Meu Drive`; dentro dela é criada `ControleFinanceiro-Sync\`); no celular, a mesma `ControleFinanceiro-Sync` escolhida no seletor de pastas do Android (o app do Google Drive entrega a pasta; o acesso fica guardado como permissão permanente, `ArmazenamentoSaf`). Não precisa de projeto no Google Cloud.
- **Conta do Google** (opcional): *Conectar conta do Google* abre o navegador para entrar e autorizar. Os arquivos ficam na **área do aplicativo** no Drive (`appDataFolder`: oculta, o aplicativo não vê os outros arquivos da conta — escopo `drive.appdata`). Exige o `google-oauth.json` na compilação (veja abaixo); quem sincroniza por pasta pode **mover para a conta do Google** (os arquivos são copiados e a senha continua a mesma).

1. No primeiro aparelho: escolha a pasta (ou conecte a conta), dê um nome ao aparelho e crie uma **senha** → *Criar sincronização* (envia todos os dados).
2. Nos outros: a mesma pasta (ou conta) e a mesma senha → *Entrar na sincronização* (os dados do aparelho são substituídos pelos da sincronização, depois de um backup "Antes de restaurar").

Como funciona:

- Cada aparelho grava **só os próprios** arquivos novos de alterações (`aparelhos/<id>/00000001.cfs`...) e lê os dos outros — nada é juntado ou sobrescrito. A mesma lógica serve para todos os armazenamentos (`IArmazenamentoSync`: `ArmazenamentoPasta`, `ArmazenamentoSaf` no celular e `DriveGoogle`). Os arquivos de cada aparelho são lidos em sequência: se a listagem vier sem algum (a nuvem ainda não mostrou), os seguintes esperam a próxima vez — nada é pulado. O número do último arquivo gravado também fica guardado no aparelho, para não colidir mesmo com a listagem incompleta.
- As alterações são anotadas por **gatilhos do SQLite** (inclusive exclusões em cascata e gravações em massa) e enviadas campo a campo. Cada registro tem um **Uid** global; o `Id` continua local.
- **Conflitos:** lançamentos feitos em aparelhos diferentes se somam; o mesmo campo alterado nos dois lados fica com a alteração mais recente; a exclusão vence as alterações — exceto quando o registro ainda é usado no outro aparelho (ex.: conta com lançamentos novos), que então volta a existir em todos. A mesma categoria criada nos dois lados vira uma só; ocorrências de recorrentes geradas nos dois aparelhos não duplicam.
- **Criptografia:** arquivos compactados e cifrados com AES-256-GCM; a chave vem da senha (PBKDF2-SHA256). A senha não é gravada em lugar nenhum. No computador, a chave e o acesso à conta do Google ficam protegidos pelo Windows (DPAPI); no celular, na pasta privada do aplicativo.
- **Conta do Google:** autorização OAuth de aplicativo instalado (navegador + endereço local `127.0.0.1` + PKCE). O aplicativo guarda só o token de renovação; se o acesso for removido, a tela pede para conectar de novo.
- Sincroniza ao abrir, **4 segundos depois de gravar algo** (várias gravações seguidas vão juntas; o banco avisa por `AlteracoesLocais`), a cada minuto (no celular, a cada 30 segundos com o app aberto e ao trocar de aba), ao voltar para a janela ou para o app, ao fechar a janela (ou ir para o fundo, no celular) e ao sair; o rodapé do menu mostra a situação.
- O Uid nunca é regravado numa edição (`AppDbContext` protege a coluna). A cada sincronização, uma conferência dos Uids envia como exclusão o que já foi enviado e não existe mais, e como novo o que existe e nunca foi enviado — a sincronização se corrige sozinha.
- Restaurar um backup desativa a sincronização neste aparelho (para não misturar dados antigos com os dos outros).

#### Credenciais do Google (`google-oauth.json`)

A conexão com a conta precisa de um projeto no Google Cloud (passo a passo em [docs/google-cloud.md](docs/google-cloud.md)). O arquivo de credenciais baixado de lá fica na raiz do repositório como `google-oauth.json` — **fora do Git** (`.gitignore`) e embutido na compilação. Na publicação (GitHub Actions), vem do segredo `GOOGLE_OAUTH_JSON`. Sem ele, o aplicativo funciona normalmente, só sem a opção da conta do Google. Para testar outro arquivo sem recompilar: variável `CF_GOOGLE_OAUTH` com o caminho.

## Importação de extratos

1. **Importações → Importar extrato** e selecione o PDF (ou OFX).
2. **Prévia:** o sistema lê banco, agência/conta, período e saldos e confere a integridade do extrato
   (saldo anterior + movimentações = saldo final, linha a linha). A conta é reconhecida pela agência/número
   ou criada automaticamente (saldo inicial = saldo anterior do extrato).
3. **Conferência:** cada lançamento entra como *pendente*, já com categoria sugerida. Ajuste descrição/categoria,
   marque e **aprove** ou **ignore**. Dá para salvar e continuar depois.
   - Lançamentos já importados vêm marcados como *Já importado* (não duplica).
   - Se você lançou manualmente uma conta *pendente* com o mesmo valor (±5 dias), o item aparece como *Conciliar*
     e, ao aprovar, a transação manual é confirmada em vez de duplicada.
   - A categoria escolhida é **aprendida**: o estabelecimento vira palavra-chave da categoria.
   - Aprovados podem voltar para pendente: o lançamento manual conciliado volta com a data e o valor de antes, e o termo aprendido sai da categoria.
4. O card **Saldo no sistema** mostra se o saldo do app bate com o saldo final do extrato.

Modelos de PDF suportados: **next / Bradesco — Extrato de Conta Corrente** e **fatura de cartão (leitura genérica)**. OFX: qualquer banco, de conta ou de cartão. PDF com senha: o aplicativo pede a senha para abrir (não guarda).

### Fatura do cartão de crédito

O mesmo botão importa a fatura (PDF ou OFX). O tipo é reconhecido na leitura e pode ser trocado na prévia ("Este arquivo é: Extrato de conta / Fatura de cartão").

- **Prévia:** final do cartão, vencimento, compras, estornos, pagamentos e total da fatura. O cartão é reconhecido pelo **final** (campo novo no cadastro do cartão) ou criado com os dados da fatura. O **mês da fatura** vem do vencimento e pode ser ajustado.
- **Conferência:** igual à do extrato, com sugestão de categoria e aprendizado.
  - **Pagamento da fatura anterior** fica ignorado, porque já entrou pela conta que pagou.
  - **Estornos** entram como crédito no cartão.
  - Uma compra já lançada (à mão, por recorrência ou como parcela futura) aparece como *Conciliar*: à vista pelo mesmo valor até 5 dias; parcela pelo mesmo número/total e valor (tolerância de R$ 0,10).
- **Parcelas:** ao aprovar a parcela 3/10 de uma compra nova, as parcelas 4 a 10 são lançadas nas faturas seguintes (entram na previsão e no limite). A próxima fatura importada as confirma em vez de duplicar.
- O card **Fatura no sistema** compara o total do mês no cartão com o total a pagar do documento.
- Desfazer a aprovação ou excluir a importação remove o que ela criou (inclusive as parcelas futuras ainda não confirmadas) e devolve as compras conciliadas como estavam.

A leitura genérica de PDF entende linhas "data, descrição, valor" (`15/03 LOJA 03/10 123,45` ou `15 MAR LOJA 123,45`), inclusive em duas colunas. Se a soma não bater com o total da fatura, a prévia avisa. Para um banco com layout diferente, implemente um `ILayoutExtratoPdf` próprio (veja abaixo).

### Adicionar outro banco (PDF)

Implemente `ILayoutExtratoPdf` em `src/ControleFinanceiro.Core/Extratos/Pdf/` (veja `LayoutBradescoNextPdf`, que lê
as palavras pela posição na página) e registre em `InjecaoDependencia.cs`, antes da leitura genérica de fatura (o primeiro layout que reconhece o arquivo é o usado):

```csharp
services.AddSingleton<ILayoutExtratoPdf, LayoutMeuBancoPdf>();
```

## Aplicativo Android (em desenvolvimento)

Telas do celular em **Avalonia 12** (`src/ControleFinanceiro.Movel`), sobre a mesma lógica do Windows (`ControleFinanceiro.Apresentacao`). Por enquanto: **Início** (saldo, receitas e despesas, contas a vencer, previsão, categorias, contas, últimas transações), **Transações** (lista por mês, busca, filtros, nova despesa/receita, editar, excluir; transferências entre contas, para o cartão — abater a fatura ou aumentar o limite — e do cartão, com o resumo do que vai acontecer), **Contas** (saldo total e previsto, saldo de cada conta, cadastrar, editar, excluir), **Cartões** (os cartões lado a lado, limite usado e disponível, fatura de cada mês com os lançamentos, pagar a fatura, adiantar a fatura ou aumentar o limite, cadastrar, editar, excluir) e **Mais**, com **Orçamentos** (gasto de cada limite no mês, com barra verde/âmbar/vermelha, cadastrar com a média dos últimos meses como referência), **Gráficos** (período de 3, 6 ou 12 meses, totais, barras de receitas e despesas por mês e ranking de despesas e receitas por categoria — desenhados com o próprio Avalonia, sem biblioteca de gráficos), **Recorrentes** (quanto entra e sai por mês, frequência e próxima data, busca de cobranças mensais no histórico, cadastro com a prévia das próximas datas e pausa), **Metas** (guardado e quanto falta, quanto guardar por mês até a data, valor manual ou saldo de uma conta), **Empréstimos e dívidas** (o que você deve e o que te devem, parcelas pagas, próxima parcela com pagar/receber, cadastro com o resumo de juros), **Categorias** (despesas e receitas, palavras-chave, movimentação interna, cor e subcategorias), **Aparência** (tema claro, escuro ou o do celular: as cores ficam em `ThemeDictionaries` no `App.axaml` e as telas usam `DynamicResource`), **Lembretes** (notificação das contas e faturas a vencer ou atrasadas, faturas fechando e orçamentos, com 1, 3, 5 ou 7 dias de antecedência: um alarme do Android confere às 9h e às 21h com o app fechado, é criado ao abrir o app (sem remarcar um que já existe) e ao ligar o celular, e abrir o app também confere; usa o mesmo `LembreteService` do Windows e não repete o aviso; tocar abre a fatura em Cartões, Orçamentos ou o Início), **Notificações dos bancos**, **Sincronizar** e **Bloqueio do app** (digital pelo `BiometricPrompt` do Android ou PIN de 4 a 8 números, ao abrir e ao voltar depois de 0, 1, 5 ou 15 minutos; o PIN fica só como hash PBKDF2-SHA256 com sal em `bloqueio.json`, na pasta privada, fora da sincronização; 5 erros seguidos fazem esperar 30 s, dobrando a cada nova rodada, e a contagem fica gravada; opcional: esconder o conteúdo na tela de apps recentes, o que também impede prints) (escolhe a pasta ControleFinanceiro-Sync do Google Drive e entra na sincronização do computador). Os dados ficam na pasta privada do aplicativo. **Atalhos do ícone:** segurando o ícone na tela inicial, **Nova despesa**, **Nova receita** e **Transferir** abrem o app direto no lançamento (atalhos dinâmicos do Android, registrados a cada abertura; dá para arrastar para a tela inicial).

**Novidades do celular (0.13):**
- **Widget na tela inicial** (`WidgetResumo`, Android `AppWidgetProvider`): saldo das contas, o que vence nos próximos 7 dias (atrasadas em vermelho) e botões **− Despesa** / **+ Receita**, que abrem o app direto no lançamento (o mesmo caminho dos atalhos do ícone). Atualiza a cada 30 minutos e quando o app vai para o fundo, recebe a sincronização ou lança uma notificação de banco. Com o bloqueio do app ligado, os valores aparecem como `R$ ••••`. O texto sai de `Core/Resumos/ResumoTelaInicial` (testado).
- **Importar extrato** (Mais › Importar extrato): a mesma importação do computador (`ImportacoesViewModel`), com tela própria: o arquivo OFX/PDF é escolhido no seletor do Android e copiado para a pasta do app; prévia (conta ou cartão, mês da fatura), conferência com categoria e subcategoria, aprovar/ignorar marcados e histórico. PDF com senha pede a senha num diálogo (não é guardada).
- **Revisar as lançadas sozinhas**: a faixa "Bancos: N para revisar" leva às lançadas pelos bancos confiáveis ainda não conferidas; dá para trocar a categoria e marcar **Sempre usar esta categoria** — a descrição vira palavra-chave da categoria (e sai das outras do mesmo tipo), então a próxima vez já vem certa.
- **Relatório do mês** (Mais › Relatório do mês): entradas, saídas e resultado comparados com o mês anterior, gastos por categoria com a variação e os 5 maiores gastos (`Core/Resumos/RelatorioMes`, testado). **Gerar PDF e compartilhar** desenha o PDF A4 com o próprio Android (`PdfDocument`) e abre a janela de compartilhar (o arquivo vai pelo `FileProvider`, do cache do app).

**Notificações dos bancos** (sino em Transações): com o acesso a notificações liberado (Configurações › Acesso a notificações; num APK instalado fora da loja, o Android 13+ pede antes *Permitir configurações restritas* nas informações do app), o serviço `OuvinteNotificacoes` lê cada notificação na hora. Ao ser ligado (ou religado), ao abrir o app e ao voltar para ele, lê também as notificações que ainda estão abertas na barra e, se o Android o desligou (economia de bateria da Xiaomi, por exemplo), pede para religar; a tela mostra o último aviso lido (só o nome do app) e tem "Procurar nas notificações abertas". Só as que parecem movimentação — valor em R$ com compra, Pix, pagamento, estorno... (`LeitorNotificacaoBancaria`, em Core, com testes) — ficam guardadas em `notificacoes-bancos.json`, na pasta privada do app; códigos, faturas, ofertas e avisos de limite são descartados, e nada sai do celular. Cada movimentação aparece para conferir: **Lançar** abre o editor de transação preenchido (valor, data, descrição, o cartão pelo final ou a conta usada da última vez com aquele app, e a categoria sugerida pelas palavras-chave); ao salvar, ela sai da lista. **Lançar sozinho:** em cada banco marcado como confiável, a movimentação vira transação assim que a notificação chega, mesmo com o app fechado (`MontadorLancamento`, em Core, com testes: pelo texto, Pix, transferência, boleto, débito e recebimentos vão para a última conta usada com o banco e compras no crédito para o cartão pelo final ou o último cartão do banco, lembrados separadamente; categoria sugerida; sem saber onde, fica para conferir). As lançadas sozinhas aparecem em "Lançadas sozinhas", com **Desfazer** (exclui a transação e devolve a movimentação para conferir).

Fica numa solução separada, `ControleFinanceiro.Movel.slnx` (o CI e o instalador do Windows não precisam das ferramentas do Android). Requer a carga de trabalho `android` (ou `maui`) do .NET, o Android SDK e um JDK 17+. Para gerar o APK assinado:

```powershell
.\instalador\gerar-apk.ps1
```

Compila sempre do zero (aproveitar uma compilação anterior já gerou APK incompleto, que não abria) e deixa `instalador\saida\ControleFinanceiro-Android-<versão>.apk`. A versão é `<ApplicationDisplayVersion>` do projeto Android; o número interno que o Android exige crescente sai dela (0.3.0 → 300). `-SemNotificacoes` gera o APK sem a leitura das notificações dos bancos (`-p:LerNotificacoes=false`).

**Instalar pelo cabo USB (se o Play Protect barrar):** o primeiro APK com a leitura de notificações (0.4.x) foi barrado pelo Google Play Protect quando instalado pelo WhatsApp — aparece só "O app não foi instalado". Depois de instalado uma vez pelo cabo, as versões seguintes voltaram a instalar pelo WhatsApp. Se o bloqueio aparecer de novo, pelo cabo a instalação passa: ative *Depuração USB* (e, na Xiaomi, *Instalar via USB*) nas Opções do desenvolvedor, conecte, autorize o computador e rode:

```powershell
& "$env:LOCALAPPDATA\Android\Sdk\platform-tools\adb.exe" install -r .\instalador\saida\ControleFinanceiro-Android-0.4.1.apk
```

`-r` instala por cima, mantendo os dados.

**Chave de assinatura:** o Android só atualiza por cima se a versão nova for assinada com a **mesma chave**. Ela fica fora do Git, em `%USERPROFILE%\ControleFinanceiro-Assinatura\` (`controlefinanceiro.keystore` + `senha.txt`) — **guarde uma cópia**: sem ela, as próximas versões só instalam desinstalando o app. O script lê a chave dali (ou de `-Chave` e da variável `CF_ANDROID_KEYSTORE_SENHA`). Sem chave, um `dotnet publish` comum assina com a chave de testes do .NET (só para desenvolvimento).

**Publicação:** a mesma tag que publica o Windows (`git tag v1.8.0` + push) gera também o APK e o anexa à Release, desde que o repositório tenha os segredos `ANDROID_KEYSTORE_BASE64` (a chave em base64) e `ANDROID_KEYSTORE_SENHA`. Suba a versão do Android no projeto quando ele mudar. Ao abrir, o app do celular consulta a última Release e, se houver APK mais novo, mostra a faixa **Versão X disponível → Baixar** (o navegador baixa; tocar no arquivo instala por cima — se o Play Protect barrar, instale pelo cabo, como acima).

**Prévia no Windows** (janela do tamanho de um celular, para desenvolver sem emulador). Com `CF_CAPTURA`, percorre as telas e salva PNGs — use sempre uma **cópia** do banco em `CF_PASTA_DADOS`:

```powershell
$env:CF_PASTA_DADOS = "C:\copia"; $env:CF_CAPTURA = "C:\capturas"; dotnet run --project src/ControleFinanceiro.Movel.Previa
```

## Arquitetura

```
src/
  ControleFinanceiro.Core            Domínio (entidades, enums), contratos de serviço,
                                     leitores de extrato (layout PDF, OFX) e categorização — sem dependências externas
  ControleFinanceiro.Infrastructure  EF Core + SQLite (migrations), serviços, leitura de PDF (PdfPig), sincronização
  ControleFinanceiro.Apresentacao    ViewModels das telas (CommunityToolkit.Mvvm, LiveCharts2) sem WPF nem Windows:
                                     servem ao app do Windows e ao futuro app Android
  ControleFinanceiro.App             WPF (Windows): telas XAML, WPF-UI (Fluent), bandeja, atualização automática,
                                     e as telas só do Windows (Lembretes, Sincronização, Backup, menu)
tests/
  ControleFinanceiro.Tests           xUnit: leitores, categorização, cartões e fluxos de serviço em SQLite real
```

- Valores monetários em `decimal`; agregações feitas em memória (o SQLite não agrega `decimal` com precisão).
- Pagamento de fatura não conta como despesa nos relatórios — as compras do cartão já contam.
- `DbContext` de vida curta via `IDbContextFactory` (adequado a desktop).
- O que depende da plataforma chega às telas compartilhadas por interfaces (`INotificacao`, `IDialogos`, `INavegacao`, `RegistroErros`); cada aplicativo registra as suas implementações e chama `AddTelasCompartilhadas()`. Os testes (`ApresentacaoTests`) abrem todas essas telas sem WPF.

### Testes

```powershell
dotnet test
```

O GitHub Actions (`.github/workflows/ci.yml`) compila e roda os testes a cada push e pull request, quando o repositório estiver no GitHub.

Para validar o leitor contra um extrato real (sem colocá-lo no repositório):

```powershell
$env:CF_EXTRATO_PDF = "C:\caminho\Extrato.pdf"; dotnet test --filter ExtratoRealTests
```

E uma fatura de cartão em PDF (sem senha), mostrando cada lançamento lido no resultado detalhado:

```powershell
$env:CF_FATURA_PDF = "C:\caminho\Fatura.pdf"; dotnet test --filter FaturaCartaoReal --logger "console;verbosity=detailed"
```

E a sincronização com uma **cópia** do banco real (migra, cria a sincronização e confere que um aparelho vazio recebe tudo, com os mesmos saldos):

```powershell
$env:CF_SYNC_BANCO = "C:\caminho\copia\financas.db"; dotnet test --filter BancoRealChegaInteiroNoOutroAparelho
```

### Migrations

```powershell
dotnet ef migrations add NomeDaMudanca -p src/ControleFinanceiro.Infrastructure -o Dados/Migrations
```

Registros inseridos por SQL numa migração precisam de `Uid` (o aplicativo preenche os vazios ao abrir). Uma coluna nova que guarde o Id de outro registro **sem** chave estrangeira deve entrar em `MapaSincronizacao.ReferenciasSemChave`.

O banco é atualizado automaticamente ao abrir o aplicativo.
