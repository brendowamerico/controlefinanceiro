# Controle Financeiro

Aplicativo desktop (Windows) para controle financeiro pessoal — simples, prático e moderno.

**Funcionalidades:** Dashboard · Contas · Transações · Cartões de Crédito (faturas, parcelamento, pagamento) · Gráficos · Categorias · Importação de extratos (PDF e OFX) com conferência e aprovação.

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
