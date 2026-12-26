# Triply — a rede social de viagens

O Triply junta, num só sítio:

- uma comunidade de viajantes, com o feed de viagens públicas, gostos e comentários;
- o planeamento de viagens: reservas, locais no mapa, plano dia a dia e tarefas;
- o controlo de despesas: orçamento previsto e gastos reais por categoria, em várias moedas;
- as contas do grupo: dividir despesas e reservas, e saber quem deve a quem.

Começa em Portugal e está preparado para crescer.

A especificação completa do produto e da arquitetura está em
[docs/triply-especificacao.md](docs/triply-especificacao.md). O projeto nasceu como "HolidayApp",
um calendário de férias, e está a ser adaptado a essa especificação por entregas.

## Arquitetura

Monólito modular em .NET 10 (LTS), com dois servidores:

```
Browser ──► Triply.Web (Blazor Web App, Interactive Auto) ──/api──► Triply.Api (REST) ──► PostgreSQL
              páginas, layout, BFF                                  Identity, regras, EF Core
```

| Projeto | Responsabilidade |
| --- | --- |
| `src/Triply.Domain` | Entidades, enums e regras de domínio (feriados, pontes, dias úteis). Sem dependências. |
| `src/Triply.Application` | DTOs, validações e interfaces dos serviços (casos de utilização). |
| `src/Triply.Infrastructure` | EF Core + PostgreSQL (Npgsql), ASP.NET Core Identity, implementação dos serviços e migrations. |
| `src/Triply.Api` | API REST (`/api`): autenticação, autorização, validação, erros (ProblemDetails), health checks e OpenAPI. |
| `src/Triply.Web` | Blazor Web App: páginas públicas estáticas (início, login, registo), o anfitrião do Interactive Auto e o proxy `/api` para a API. |
| `src/Triply.Web.Client` | Componentes interativos (correm no servidor e depois em WebAssembly). Só falam com a API por HTTP. |
| `tests/Triply.UnitTests` | Regras de domínio, validações e componentes Blazor (bUnit). |
| `tests/Triply.IntegrationTests` | A API completa contra um PostgreSQL real (WebApplicationFactory + Testcontainers). |

### Decisões técnicas

- **Dois servidores, com o padrão BFF (Backend for Frontend).** O browser só fala com o
  Triply.Web. O Triply.Web reencaminha `/api/...` para o Triply.Api (YARP), com os cookies e o
  IP real (`X-Forwarded-For`). Assim:
  - o cookie de sessão é HttpOnly, SameSite=Lax e fica no domínio da aplicação;
  - não há tokens em JavaScript nem configuração de CORS;
  - a API pode estar numa rede privada.
- **Sessão.** É a API que valida sempre a sessão, através do ASP.NET Core Identity e do
  security stamp.
  - O Triply.Web pergunta à API quem é o utilizador (`GET /api/auth/session`) em cada página
    pedida ao servidor.
  - O Triply.Web não tem acesso à base de dados nem às chaves dos cookies.
- **Interactive Auto sem prerender nas páginas da aplicação.** Na primeira visita, os
  componentes correm no servidor (Blazor Server). Depois de o WebAssembly descarregar, correm
  no browser.
  - No servidor, o `ApiSession` junta o cookie do utilizador aos pedidos à API. Fica guardado
    quando o circuito abre.
  - As páginas públicas (início, login, registo e mudar password) são estáticas. São rápidas,
    indexáveis, e as respostas HTTP conseguem entregar o cookie de sessão ao browser. Os
    componentes interativos a correr no servidor não o conseguem.
- **PostgreSQL.**
  - Migrations geradas pelo EF Core.
  - Foreign keys para `AspNetUsers`, com cascade: apagar a conta apaga os dados (RGPD).
  - Check constraints e índices nas pesquisas frequentes.
  - Cada viagem é uma linha em `Trips`. O itinerário está em `TripDays` (as notas de cada
    dia) e `TripActivities` (locais, transportes e outras atividades, com ordem, hora e sítio no mapa
    opcionais). O alojamento está em `TripAccommodations`: a reserva e o ponto no
    mapa são o mesmo registo. As outras reservas estão em `TripBookings`. As tarefas estão em `TripTasks`, com prazo e responsável
    opcionais. `VacationPlans` só guarda a forma de deslocação e a versão do plano.
  - As despesas estão em `TripExpenses`, com o valor e a moeda originais e a taxa para a moeda da viagem.
    A taxa do dia vem do Frankfurter (`IExchangeRates`), pedida pelo servidor, e pode ser mudada à mão. O orçamento está em `TripBudgets`, um valor por categoria. Gravam-se uma a uma, fora do botão "Guardar".
  - Uma despesa, reserva ou alojamento diz quem pagou (`PaidById`) e por quem se divide (`SplitBetween`), em partes
    iguais. `GroupAccounts` calcula os saldos e o menor número de transferências; os acertos ficam em `TripPayments`.
  - Guardar o plano ou mudar as datas bloqueia a linha da viagem (`LockTripAsync`): uma alteração de cada vez.
  - As chaves que cifram os cookies (Data Protection) também ficam na base de dados.
- **Fotografias fora da base de dados.** A base de dados só guarda a chave do ficheiro. Os bytes
  passam pelo `IFileStorageService`, hoje com uma pasta do servidor (`LocalFileStorage`).
  - Um provider externo (Cloudflare R2, S3 ou Azure Blob) só tem de implementar essa interface. É
    preciso quando houver várias instâncias da API.
  - A API nunca guarda o ficheiro original: verifica o formato e as dimensões, roda, reduz
    e grava em WebP (`UploadedImage`, com o SkiaSharp; `AvatarImage` e `PhotoImage` dizem as medidas). Isto tira os metadados, incluindo as
    coordenadas GPS das fotografias de telemóvel.
  - Cada pasta tem a sua regra de acesso: os avatares são de quem tem conta; as fotografias das
    publicações só abrem a quem pode ver a publicação, e as capas a quem pode ver a viagem.
  - As fotografias são enviadas antes de publicar. As que não chegam a ser publicadas só são vistas
    por quem as enviou e são apagadas ao fim de 24 horas (`DraftPhotoCleaner`).
- **Privacidade verificada num só sítio.** O `TripAccess` decide quem vê cada viagem e cada perfil, e
  é usado pelo feed, pelos perfis, pelos planos e pelos comentários. Num perfil privado, as
  publicações e as viagens públicas só são vistas pelos seguidores que o dono aceitou e por quem ele já
  adicionou a uma viagem dele. Ser adicionado por alguém não conta: senão, qualquer desconhecido
  abria um perfil privado.
- **Sem MediatR nem repositórios genéricos.** Os serviços usam o `DbContext` diretamente, com
  filtros globais por utilizador e verificação de acesso (`TripAccess`) contra IDOR.

## Requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download).
- [Docker Desktop](https://www.docker.com/products/docker-desktop/), para o PostgreSQL e os testes
  de integração.
- Um destes editores:
  - Visual Studio 2026;
  - Visual Studio 2022 (17.14 ou superior);
  - Rider;
  - VS Code com o C# Dev Kit.

## Executar em desenvolvimento

O mais simples é o script, que arranca o PostgreSQL, a caixa de correio local, a API e a Web:

```powershell
.\scripts\dev.ps1
```

Para arrancar à mão, cada comando no seu terminal:

```powershell
docker compose --profile dev up -d postgres mailpit
```

```powershell
dotnet run --project src/Triply.Api --launch-profile http
```

```powershell
dotnet run --project src/Triply.Web --launch-profile http
```

Abre http://localhost:5180 e cria uma conta. Em desenvolvimento, a API aplica as migrations
sozinha ao arrancar. O documento OpenAPI fica em http://localhost:5181/openapi/v1.json.

Os emails enviados em desenvolvimento não saem do PC: ficam no Mailpit, em http://localhost:8025.

No Visual Studio: abre `Triply.slnx` e escolhe **Configure Startup Projects → Multiple startup
projects**, com o `Triply.Api` e o `Triply.Web` em **Start**.

### Configuração

| Chave | Onde | Para quê |
| --- | --- | --- |
| `ConnectionStrings:Triply` | API | PostgreSQL. Em desenvolvimento vem do `appsettings.Development.json` (contentor local). Em produção, usar a variável de ambiente `ConnectionStrings__Triply`. |
| `Auth:InviteCode` | API | Opcional. Se estiver definido, o registo pede este código (beta fechada). |
| `Auth:SessionCheckInterval` | API | De quanto em quanto tempo se verifica o security stamp (por omissão, 1 minuto). |
| `Database:MigrateOnStartup` | API | Aplicar as migrations ao arrancar fora de desenvolvimento (por omissão, `false`). |
| `Email:Host`, `Email:Port`, `Email:Username`, `Email:Password` | API | Servidor SMTP. Sem `Email:Host` não se enviam emails: não há recuperação de password nem se exige a confirmação do email. |
| `Email:RequireTls` | API | Exige ligação cifrada ao servidor SMTP (por omissão, `true`). |
| `Email:FromAddress`, `Email:FromName` | API | Remetente dos emails. |
| `Email:PublicUrl` | API | Endereço público da Web, usado nos links dos emails (ex.: `https://triply.pt`). |
| `ExchangeRates:BaseUrl` | API | Serviço das taxas de câmbio (por omissão, `https://api.frankfurter.dev/`). Aceita um [Frankfurter alojado por ti](https://frankfurter.dev/deploy/). Vazio desliga as taxas automáticas. |
| `Storage:LocalPath` | API | Pasta das fotografias enviadas (por omissão, `App_Data/uploads`). No Docker é o volume `uploads`. |
| `Storage:UploadsPerMinute` | API | Quantas fotografias cada conta pode enviar por minuto (por omissão, 40). |
| `Legal:ResponsibleName`, `Legal:ContactEmail` | Web | Quem é o responsável por este servidor. Aparece nos termos e na política de privacidade: preenche antes de abrir o site ao público (RGPD). |
| `Api:BaseUrl` | Web | Endereço interno da API (por omissão, `http://localhost:5181/`). |

Nunca ponhas segredos nos `appsettings`. Usa variáveis de ambiente, `dotnet user-secrets`
(o projeto da API já tem `UserSecretsId`) ou o cofre de segredos do alojamento.

## Migrations

As migrations ficam em `src/Triply.Infrastructure/Persistence/Migrations` e são sempre geradas
pelo EF Core:

```powershell
dotnet tool restore
```

```powershell
dotnet ef migrations add NomeDaAlteracao -p src/Triply.Infrastructure -s src/Triply.Api -o Persistence/Migrations
```

Para aplicar à mão (por exemplo, num pipeline de deployment), gera um script idempotente e
revê-o antes de o correr:

```powershell
dotnet ef migrations script --idempotent -p src/Triply.Infrastructure -s src/Triply.Api -o migrations.sql
```

Em produção, faz sempre um backup antes de aplicar migrations (`pg_dump`). Nunca apliques
automaticamente migrations que apagam colunas ou tabelas.

## Testes

```powershell
dotnet test tests/Triply.UnitTests
```

```powershell
dotnet test tests/Triply.IntegrationTests
```

Os testes de integração arrancam um PostgreSQL num contentor (Testcontainers), por isso o Docker
tem de estar a correr. Cada teste usa uma base de dados nova, criada pelas migrations. Na
integração contínua (GitHub Actions, `.github/workflows/ci.yml`), correm os dois conjuntos e
compilam-se as imagens Docker.

## Deployment com Docker

```powershell
docker compose --profile app up -d --build
```

Este comando arranca três contentores:

- o PostgreSQL, apenas na rede interna;
- a API, sem porta pública;
- a Web, na porta `8080`.

Em produção, a Web deve ficar atrás de um proxy com HTTPS (Caddy, Nginx, Azure Front Door…). Os
segredos vão num ficheiro `.env`, que está fora do Git:

```
POSTGRES_PASSWORD=uma-password-forte
INVITE_CODE=
MIGRATE_ON_STARTUP=true

SMTP_HOST=smtp.exemplo.pt
SMTP_PORT=587
SMTP_USERNAME=
SMTP_PASSWORD=
EMAIL_FROM=nao-responder@exemplo.pt
PUBLIC_URL=https://exemplo.pt

LEGAL_NAME=Nome do responsável
LEGAL_EMAIL=privacidade@exemplo.pt
```

As fotografias ficam no volume `uploads`. Inclui-o nos backups, junto com a base de dados.

Os health checks ficam em `/health`, tanto na API (inclui a base de dados) como na Web.

## O que já faz

- **Página inicial pública** (`/`) com a apresentação do Triply. Quem já tem sessão vai direto
  para o feed.
- **Contas** com ASP.NET Core Identity:
  - registo;
  - login com email ou nome de utilizador;
  - perfil com fotografia, biografia e país;
  - mudar de email, com confirmação no endereço novo;
  - confirmação de email, necessária para publicar e comentar;
  - recuperação de password por email;
  - bloqueio após 5 tentativas erradas e limite de tentativas por IP;
  - mudar o nome, o nome de utilizador e a password (as sessões noutros dispositivos terminam);
  - privacidade: perfil privado, não ser encontrado pelo email e limitar quem me adiciona a viagens;
  - descarregar os dados e apagar a conta (RGPD).
- **Feed** (`/feed`): as publicações e as viagens públicas da comunidade, das mais recentes para as
  mais antigas, com gostos e comentários.
- **Publicações** (`/posts/new`, `/posts/{id}`): até 10 fotografias, com legenda e, se a pessoa
  quiser, a viagem de que falam. O nome de uma viagem privada só aparece a quem a pode ver.
- **Perfis** (`/profile/{username}`): quem é a pessoa, o que publicou e as viagens que tornou públicas. Como o feed,
  só os vê quem tem conta.
- **Seguidores**: seguir pessoas a partir do perfil, ver as listas (`/profile/{username}/followers` e
  `/following`) e ter um feed só de quem se segue (`/feed?view=following`). Num perfil privado, seguir
  é um pedido que o dono aceita ou recusa.
- **Guardados** (`/feed?view=saved`): publicações e viagens guardadas para ver mais tarde. Só a própria
  pessoa os vê, e o que deixar de poder ver sai da lista.
- **Termos de utilização e política de privacidade** (`/terms`, `/privacy`). Descrevem o que a
  aplicação faz hoje; convém um jurista revê-los antes do lançamento.
- **Viagens** (`/trips`), cada uma com:
  - título, datas, destino, país, moeda, descrição e notas (`/trips/new` ou "Detalhes" no planeador);
  - fotografia de capa, que aparece nos cartões, no resumo e no feed (aí, no lugar do mapa);
  - o resumo (`/trips/{id}`);
  - o planeador (`/trips/{id}/edit`), com atividades (com ou sem sítio no mapa, com hora), alojamento, outras reservas, tarefas e plano
    dia a dia;
  - o orçamento por categoria e as despesas, com moeda, taxa de câmbio, dia e quem pagou;
  - as contas do grupo: dividir despesas, reservas e alojamento, quem deve a quem e o registo dos pagamentos;
  - partilha com amigos, que podem editar ou só ver;
  - a opção de a tornar pública;
  - exportação para PDF.
- **Mapa** (`/map`): todas as viagens, os países visitados e os locais acrescentados à mão.
- **Calendário** (`/calendar`):
  - feriados portugueses (nacionais, Carnaval e feriado municipal);
  - dias úteis de férias;
  - sugestões de pontes.
- **Navegação**: barra lateral no computador e barra inferior no telemóvel, com modo claro e
  claro por omissão e fundo escuro nas Definições.

### Rotas

| Rota | Página |
| --- | --- |
| `/` | Início (pública) |
| `/login`, `/register` | Entrar e criar conta (públicas) |
| `/forgot-password`, `/reset-password` | Recuperar password (públicas) |
| `/confirm-email` | Confirmar email (pública) |
| `/terms`, `/privacy` | Termos de utilização e política de privacidade (públicas) |
| `/feed` | Feed |
| `/explore` | Explorar (em construção: fase 6) |
| `/trips` | As minhas viagens |
| `/trips/new` | Criar uma viagem |
| `/trips/{id}` | Resumo da viagem (só de leitura e PDF) |
| `/trips/{id}/edit` | Planear a viagem |
| `/map` | Onde já estive |
| `/calendar` | Calendário e feriados |
| `/settings` | Perfil e definições |
| `/profile/{username}` | Perfil de alguém |
| `/account/password`, `/account/email` | Mudar password, mudar email |
| `/confirm-email-change` | Confirmar o email novo (pública) |

### API

| Método | Rota | Descrição |
| --- | --- | --- |
| POST | `/api/auth/register` | Criar conta (e iniciar sessão) |
| POST | `/api/auth/login` | Iniciar sessão (email ou nome de utilizador) |
| POST | `/api/auth/logout` | Terminar sessão |
| POST | `/api/auth/forgot-password`, `/api/auth/reset-password` | Pedir o email de recuperação / escolher a password nova |
| POST | `/api/auth/confirm-email` | Confirmar o email |
| GET | `/api/auth/session` | Quem tem a sessão iniciada |
| GET | `/api/auth/registration` | Se o registo pede código de convite |
| GET / PUT / DELETE | `/api/me` | A minha conta / mudar o nome / apagar a conta e os dados |
| PUT | `/api/me/username` | Mudar o nome de utilizador |
| POST | `/api/me/password` | Mudar a password |
| POST | `/api/me/confirmation-email` | Voltar a enviar o link de confirmação |
| PUT | `/api/me/profile` | Mudar a biografia e o país |
| PUT | `/api/me/privacy` | Mudar as opções de privacidade |
| PUT / DELETE | `/api/me/avatar` | Mudar a fotografia (o ficheiro vai no corpo do pedido, até 5 MB) / tirá-la |
| GET | `/api/files/avatars/{nome}` | Uma fotografia de perfil (só com sessão) |
| POST | `/api/me/email` | Pedir para mudar de email (envia um link ao endereço novo) |
| POST | `/api/auth/confirm-email-change` | Passar a usar o email novo |
| GET | `/api/profiles/{username}` | O perfil de alguém |
| PUT / DELETE | `/api/profiles/{username}/follow` | Seguir, ou pedir para seguir um perfil privado / deixar de seguir |
| GET | `/api/profiles/{username}/followers`, `/following` | Os seguidores / quem a pessoa segue (só quem pode ver o perfil) |
| GET | `/api/me/follow-requests` | Os pedidos para me seguirem |
| PUT / DELETE | `/api/me/followers/{username}` | Aceitar um pedido / recusá-lo ou tirar um seguidor |
| GET | `/api/me/export` | Descarregar os meus dados (JSON) |
| GET | `/api/events?year=2026` | Entradas do ano (as viagens aparecem como férias) |
| GET / POST / PUT / DELETE | `/api/events/{id}` | Uma entrada |
| GET / PUT | `/api/trips/{id}/plan` | Plano da viagem |
| GET / POST | `/api/trips/{id}/expenses` | Orçamento, despesas e participantes / juntar uma despesa (dono e quem pode editar) |
| PUT / DELETE | `/api/trips/{id}/expenses/{expenseId}` | Mudar / apagar uma despesa (dono e quem pode editar) |
| POST | `/api/trips/{id}/payments` | Registar dinheiro que uma pessoa deu a outra (dono e quem pode editar) |
| DELETE | `/api/trips/{id}/payments/{paymentId}` | Apagar esse registo (dono e quem pode editar) |
| PUT | `/api/trips/{id}/budget/{category}` | O orçamento de uma categoria (dono e quem pode editar) |
| GET / POST | `/api/trips` | As minhas viagens, com o resumo do plano / criar uma |
| GET / PUT / DELETE | `/api/trips/{id}` | Os dados de uma viagem / mudá-los (dono e quem pode editar) / apagá-la (dono) |
| PUT / DELETE | `/api/trips/{id}/cover` | Mudar a fotografia de capa (o ficheiro vai no corpo do pedido, até 10 MB) / tirá-la (dono e quem pode editar) |
| PUT | `/api/trips/{id}/landscape` | Paisagem do cartaz, quando não há capa (`null`: automática) |
| GET | `/api/files/trips/{nome}` | A capa de uma viagem (só quem pode ver a viagem) |
| GET | `/api/calendar/{year}/holidays` | Feriados do ano |
| GET | `/api/calendar/{year}/summary` | Saldo de férias e pontes |
| GET / PUT | `/api/settings` | Definições |
| GET / PUT | `/api/trips/{id}/sharing` | Quem vê a viagem / pública ou privada (dono) |
| POST | `/api/trips/{id}/sharing/members` | Adicionar alguém por email ou nome de utilizador (dono) |
| PUT / DELETE | `/api/trips/{id}/sharing/members/{username}` | Pode editar ou só ver (dono) / tirar alguém ou sair |
| GET | `/api/feed?skip=0&user=ana` | O feed: publicações e viagens públicas, 10 de cada vez (`user`: só as de uma pessoa; `following=true`: só de quem sigo) |
| PUT / DELETE | `/api/trips/{id}/like` | Gostar / deixar de gostar |
| GET / POST | `/api/trips/{id}/comments` | Comentários / escrever um |
| DELETE | `/api/trips/{id}/comments/{commentId}` | Apagar um comentário (o autor ou o dono da viagem) |
| POST | `/api/posts/photos` | Enviar uma fotografia para uma publicação (o ficheiro vai no corpo do pedido, até 10 MB) |
| DELETE | `/api/posts/photos/{id}` | Desistir de uma fotografia ainda não publicada |
| POST | `/api/posts` | Publicar as fotografias enviadas, com legenda e viagem opcionais |
| GET / DELETE | `/api/posts/{id}` | Uma publicação / apagá-la (o autor) |
| … | `/api/posts/{id}/like`, `/api/posts/{id}/comments` | Gostos e comentários, como nas viagens |
| GET | `/api/files/posts/{nome}` | Uma fotografia de uma publicação (só quem a pode ver) |
| GET | `/api/saved?skip=0` | O que guardei, 10 de cada vez |
| PUT / DELETE | `/api/trips/{id}/save`, `/api/posts/{id}/save` | Guardar / deixar de guardar |
| GET / POST / DELETE | `/api/visited` | Sítios onde já estive (acrescentados à mão) |

## Roadmap

As fases estão descritas na secção 16 da especificação.

| Fase | Estado |
| --- | --- |
| 1. Fundação | **Concluída**: solução Triply, PostgreSQL, Identity, Blazor Web App (Interactive Auto), BFF, layout, Docker e CI. |
| 2. Utilizadores | **Concluída**: confirmação de email, recuperação de password, mudança de email, perfis, avatar, privacidade e páginas legais. |
| 3. Rede social | **Concluída**: publicações com fotografias, gostos, comentários, seguidores e guardados. |
| 4. Viagens | **Concluída**: entidade `Trip` própria, com destino, país, moeda e fotografia de capa, e dias, atividades, alojamento, reservas e tarefas em tabelas. |
| 5. Gestão financeira | **Concluída**: despesas e orçamento em tabelas próprias, várias moedas, divisão de custos, quem deve a quem, pagamentos e taxas de câmbio automáticas. |
| 6–8 | Descoberta, comunidade e lançamento. |
