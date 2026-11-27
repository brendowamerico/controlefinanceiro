# Controle Financeiro

Aplicativo desktop (Windows) para controle financeiro pessoal — simples, prático e moderno.

**Funcionalidades:** Dashboard · Contas · Transações · Lançamentos recorrentes · Cartões de Crédito (faturas, parcelamento, pagamento) · Gráficos · Categorias · Importação de extratos (PDF e OFX) com conferência e aprovação.

## Como executar

Requisitos: Windows 10/11 e [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet run --project src/ControleFinanceiro.App
```

Gerar um executável para uso diário (pasta `publicar/`):

```powershell
dotnet publish src/ControleFinanceiro.App -c Release -r win-x64 --self-contained false -o publicar
```

Os dados ficam em `%LOCALAPPDATA%\ControleFinanceiro\financas.db` (SQLite). Erros inesperados são registrados em `erros.log` na mesma pasta. Para usar outra pasta (ex.: testes), defina a variável `CF_PASTA_DADOS`.

### Lançamentos recorrentes

Na tela **Recorrentes** ficam aluguel, salário, assinaturas e outras contas fixas (semanal, quinzenal, mensal, bimestral, trimestral, semestral ou anual, com data final opcional).

- **Em conta:** os lançamentos são criados como *pendentes* até o fim do mês seguinte. Entram no saldo previsto e, na importação do extrato, são conciliados em vez de duplicados. Com **valor variável** (energia, água), a conciliação usa a categoria e o lançamento fica com o valor do extrato.
- **No cartão:** a compra é lançada já efetivada no dia da cobrança, na fatura correspondente.
- Os lançamentos são gerados ao abrir o aplicativo e ao salvar. Uma ocorrência excluída não volta.
- Editar, pausar ou excluir refaz ou remove só os lançamentos pendentes de hoje em diante; o que já foi confirmado e o histórico não mudam.

### Backup

Os backups ficam em `%LOCALAPPDATA%\ControleFinanceiro\backups` e são gerenciados na tela **Backup**:

- **Diário:** ao abrir o aplicativo, se ainda não houver backup no dia (mantidos os 10 mais recentes).
- **Antes de atualização:** antes de aplicar migrações num banco existente (mantidos 5). Se o backup falhar, o banco não é alterado.
- **Antes de restaurar:** os dados atuais são guardados antes de qualquer restauração (mantidos 5).
- **Manual:** botão "Fazer backup agora"; nunca é apagado automaticamente.

"Salvar cópia em..." grava uma cópia em outro lugar (pendrive, pasta da nuvem). A restauração aceita um backup da lista ou qualquer arquivo salvo, confere a integridade e se o arquivo é deste aplicativo, e atualiza a estrutura se ele for de uma versão anterior.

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
4. O card **Saldo no sistema** mostra se o saldo do app bate com o saldo final do extrato.

Modelos de PDF suportados: **next / Bradesco — Extrato de Conta Corrente**. OFX: qualquer banco.

### Adicionar outro banco (PDF)

Implemente `ILayoutExtratoPdf` em `src/ControleFinanceiro.Core/Extratos/Pdf/` (veja `LayoutBradescoNextPdf`, que lê
as palavras pela posição na página) e registre em `InjecaoDependencia.cs`:

```csharp
services.AddSingleton<ILayoutExtratoPdf, LayoutMeuBancoPdf>();
```

## Arquitetura

```
src/
  ControleFinanceiro.Core            Domínio (entidades, enums), contratos de serviço,
                                     leitores de extrato (layout PDF, OFX) e categorização — sem dependências externas
  ControleFinanceiro.Infrastructure  EF Core + SQLite (migrations), serviços, leitura de PDF (PdfPig)
  ControleFinanceiro.App             WPF + MVVM (CommunityToolkit.Mvvm), WPF-UI (Fluent), LiveCharts2
tests/
  ControleFinanceiro.Tests           xUnit: leitores, categorização, cartões e fluxos de serviço em SQLite real
```

- Valores monetários em `decimal`; agregações feitas em memória (o SQLite não agrega `decimal` com precisão).
- Pagamento de fatura não conta como despesa nos relatórios — as compras do cartão já contam.
- `DbContext` de vida curta via `IDbContextFactory` (adequado a desktop).

### Testes

```powershell
dotnet test
```

Para validar o leitor contra um extrato real (sem colocá-lo no repositório):

```powershell
$env:CF_EXTRATO_PDF = "C:\caminho\Extrato.pdf"; dotnet test --filter ExtratoRealTests
```

### Migrations

```powershell
dotnet ef migrations add NomeDaMudanca -p src/ControleFinanceiro.Infrastructure -o Dados/Migrations
```

O banco é atualizado automaticamente ao abrir o aplicativo.
