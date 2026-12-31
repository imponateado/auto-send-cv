# AutoSendCv

Monitora grupos de WhatsApp, indexa cada mensagem como vaga e compara com o currículo salvo. Quando a LLM confirma o match, dispara a candidatura por e-mail ou WhatsApp.

## Como utilizar o projeto?

- O **.NET SDK 10** precisa ser instalado;
- **Go 1.26+**, para compilar a ponte do WhatsApp;
- [Ollama](https://ollama.com) com `ollama pull nomic-embed-text`;
- uma LLM com API compatível com a da OpenAI (veja [LLM](#llm)).

**Linux/macOS:**

```bash
cp .env.example .env   # preencha as chaves
dotnet run --project src/AutoSendCv           # servidor
dotnet run --project src/AutoSendCv.Desktop   # app, em outro terminal
```

**Windows:** dois cliques em `dois cliques aqui.cmd`. Se faltar o .NET SDK ou o Go, ele baixa versões portáteis em `.tools\`.

O servidor escuta em `http://localhost:8080` (a porta vem de `PORT`) e documenta as rotas em `/swagger`. O app se conecta nesse endereço; para outro, mude o campo **Servidor** ou passe a URL como argumento. Fechar o app não para o servidor nem o monitoramento dos grupos.

Para gerar o app de um sistema sem precisar do .NET instalado nele: `dotnet publish src/AutoSendCv.Desktop -c Release -r <rid> --self-contained`, com `win-x64`, `osx-arm64` ou `linux-x64`.

O `.env`, o `db/`, o `MatchPrompt.MD` e os `log_<timestamp>.txt` ficam no diretório de trabalho: a raiz do repositório com `dotnet run`, ou a pasta de onde você chamar o executável publicado.

### LLM

Preencha no `.env` `OPENAI_API_HOST`, `OPENAI_API_MODEL` e `OPENAI_API_KEY`. O host é a URL base, até antes de `/chat/completions`; o `.env.example` traz a de vários provedores. O modelo precisa ler imagens, ou então defina um que leia em `OPENAI_API_VISION_MODEL`.

`OPENAI_FALLBACK_API_*` tem os mesmos campos e é opcional. Cada provedor é tentado até 3 vezes em falha de rede ou erro 5xx. Em 429 ou timeout (`OPENAI_API_TIMEOUT_SECONDS`, 120 s), o primeiro passa direto para o fallback.

A aba **LLM** do app (ou `POST /api/v1/llm/test`) testa os dois provedores separadamente — uma chamada de texto e uma de visão em cada, sem retry e com prazo de 30 s por chamada.

### Contas de e-mail (OAuth)

Cadastre no Google ou na Microsoft um aplicativo **Web** com a URI de redirecionamento `<OAUTH_BASE_URL>/api/v1/oauth/google/callback` (ou `/microsoft/callback`) e preencha no `.env` o par `*_CLIENT_ID` e `*_CLIENT_SECRET`. O Google precisa da Gmail API habilitada. A Microsoft precisa das permissões delegadas **User.Read** e **Mail.Send**.
