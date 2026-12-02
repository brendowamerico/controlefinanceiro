# Projeto no Google Cloud (sincronização pela conta do Google)

Para o aplicativo acessar a área dele no seu Google Drive, ele precisa de uma identificação no Google: um **projeto no Google Cloud** com um **cliente OAuth**. É gratuito e você só faz isso uma vez. Leva uns 10 minutos.

Use a **mesma conta do Google** que vai sincronizar.

## 1. Criar o projeto

1. Abra <https://console.cloud.google.com/> e entre com a sua conta (se for o primeiro acesso, aceite os termos).
2. No seletor de projetos (no alto, ao lado do logotipo), clique em **Novo projeto**.
3. Nome: `Controle Financeiro` → **Criar**. Espere a notificação e selecione o projeto criado.

## 2. Ativar a API do Google Drive

1. Abra <https://console.cloud.google.com/apis/library/drive.googleapis.com> (confira se o projeto selecionado é o `Controle Financeiro`).
2. Clique em **Ativar**.

## 3. Registrar o aplicativo (tela de consentimento)

1. Abra <https://console.cloud.google.com/auth/overview> → **Primeiros passos** (*Get started*).
2. **Informações do app:** nome `Controle Financeiro`; e-mail de suporte: o seu → **Próxima**.
3. **Público-alvo:** **Externo** → **Próxima**.
4. **Dados de contato:** o seu e-mail → **Próxima**.
5. Aceite a política de dados → **Continuar** → **Criar**.

## 4. Permissões (escopos)

1. No menu da esquerda, **Acesso a dados** (*Data Access*) → **Adicionar ou remover escopos**.
2. Marque (use o filtro para achar):
   - `.../auth/drive.appdata` — *ver, criar e excluir os próprios dados de configuração no Google Drive*;
   - `openid`;
   - `.../auth/userinfo.email`.
3. **Atualizar** → **Salvar**.

São escopos **não sensíveis**: o aplicativo só enxerga a área dele (oculta) no Drive, nunca os seus arquivos, e por isso o Google não exige verificação.

## 5. Publicar o aplicativo

O Google só deixa publicar com a página inicial e a política de privacidade preenchidas:

1. No menu da esquerda, **Branding**.
2. **Página inicial do aplicativo:** `https://github.com/brendowamerico/controlefinanceiro`.
3. **Link da Política de Privacidade:** `https://github.com/brendowamerico/controlefinanceiro/blob/main/PRIVACIDADE.md`.
4. **Domínios autorizados:** `github.com` → **Salvar**.

Depois:

1. No menu da esquerda, **Público-alvo** (*Audience*).
2. Em **Status de publicação**, clique em **Publicar app** → **Confirmar**. O status passa para **Em produção**.

> Importante: em "Teste", o Google derruba o acesso a cada 7 dias e o aplicativo pediria para conectar de novo toda semana. "Em produção" não tem esse limite. Como os escopos não são sensíveis, publicar não exige verificação — o app continua só seu (ninguém mais sabe que ele existe).

## 6. Criar o cliente e baixar as credenciais

1. No menu da esquerda, **Clientes** → **Criar cliente**.
2. **Tipo de aplicativo:** **App para computador** (*Desktop app*). Nome: `Controle Financeiro` → **Criar**.
3. Na janela que aparece, clique em **Fazer o download do JSON** (*Download JSON*). **Faça isso agora:** o segredo do cliente só aparece nesse momento.
4. Renomeie o arquivo baixado (`client_secret_....json`) para **`google-oauth.json`** e coloque-o na **raiz do projeto**, ao lado do `README.md`.

O mesmo cliente serve para o computador e o celular. O arquivo fica fora do Git (`.gitignore`); não o publique.

## 7. Na hora de conectar

- O navegador abre a página do Google: escolha a conta e autorize.
- Se aparecer **"O Google não verificou este app"**, clique em **Avançado** → **Acessar Controle Financeiro** (o app é seu).
- No celular, depois de autorizar, **volte para o aplicativo** (a página do navegador pode ficar carregando até você voltar).

## Publicação pelo GitHub (instalador do Windows)

A versão publicada pelo GitHub Actions lê o arquivo do segredo **`GOOGLE_OAUTH_JSON`** do repositório (Settings → Secrets and variables → Actions → *New repository secret*, com o conteúdo inteiro do `google-oauth.json`). Ou pela linha de comando:

```powershell
Get-Content google-oauth.json -Raw | gh secret set GOOGLE_OAUTH_JSON
```

## Para tirar o acesso

Em <https://myaccount.google.com/connections>, remova o **Controle Financeiro**. Os aparelhos passam a pedir para conectar de novo.
