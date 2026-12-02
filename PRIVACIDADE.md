# Política de privacidade — Controle Financeiro

O Controle Financeiro é um aplicativo de controle financeiro pessoal (computador e celular Android). Ele não tem servidor próprio, não tem anúncios e não envia dados para o desenvolvedor nem para terceiros.

## Onde ficam os dados

- **No aparelho:** contas, cartões, transações e configurações ficam num banco de dados na pasta privada do aplicativo.
- **Sincronização (opcional):** quando ativada, as alterações são **criptografadas no aparelho** com uma chave derivada da senha da sincronização e gravadas numa pasta escolhida pela pessoa ou na área do aplicativo no Google Drive da própria pessoa. A senha não é guardada e ninguém sem ela consegue ler os arquivos.

## Acesso à conta do Google

Ao conectar a conta do Google, o aplicativo pede apenas:

- `drive.appdata`: a **área oculta do próprio aplicativo** no Google Drive, onde ficam os arquivos criptografados da sincronização. O aplicativo **não vê** os outros arquivos do Drive;
- `openid` e `email`: o endereço de e-mail da conta, para mostrar na tela qual conta está conectada.

O acesso fica guardado só no aparelho e pode ser removido a qualquer momento em <https://myaccount.google.com/connections>. O uso das informações recebidas das APIs do Google segue a [Política de dados do usuário dos serviços de API do Google](https://developers.google.com/terms/api-services-user-data-policy), incluindo os requisitos de uso limitado.

## Notificações dos bancos (celular, opcional)

Com o acesso liberado pela pessoa, o aplicativo lê as notificações do celular para encontrar movimentações de bancos. Só as que parecem movimentação ficam guardadas, na pasta privada do aplicativo. As outras são descartadas na hora, e nada sai do celular.

## Exclusão

Desinstalar o aplicativo apaga os dados do aparelho. Os arquivos da sincronização no Google Drive saem ao desativar a sincronização ou ao remover o acesso do aplicativo na conta do Google.

## Contato

Dúvidas: abra uma *issue* em <https://github.com/brendowamerico/controlefinanceiro/issues>.
