# Triply (antigo HolidayApp)

A especificação completa do produto está em [docs/triply-especificacao.md](docs/triply-especificacao.md).
Lê-a antes de qualquer trabalho novo. O desenvolvimento faz-se por entregas pequenas, pelas fases
da secção 16.

## Ponto de situação

**Fase 1 (fundação): concluída.**

- Solução `Triply.slnx`.
- Projetos `Triply.Domain`, `Application`, `Infrastructure`, `Api`, `Web` e `Web.Client`.
- PostgreSQL (Npgsql) e ASP.NET Core Identity.
- Blazor Web App com Interactive Auto.
- BFF: o `Triply.Web` reencaminha `/api` para o `Triply.Api`.
- Interface em PT-PT, layout com barra lateral e barra inferior, e landing page.
- Docker, CI e README.

**Fase 2 (utilizadores): concluída.**

Confirmação de email, recuperação de password, mudança de email e perfis
(`/profile/{username}`, com fotografia, biografia e país). Os emails passam pela `EmailQueue` e saem
por SMTP (`Triply.Infrastructure/Email`). Publicar e comentar exigem o email confirmado
(`TripAccess.CanPublishAsync`), e por email só se encontram contas confirmadas.
Os ficheiros enviados passam pelo `IFileStorageService` (hoje `LocalFileStorage`, em
`Triply.Infrastructure/Storage`). `AppUser.AvatarUrl` guarda a chave do ficheiro, não um URL. O
endpoint `/api/files/avatars` mostra os ficheiros a qualquer conta. Cada pasta nova precisa do seu
endpoint, com a sua verificação de acesso (ver `/api/files/posts` e `/api/files/trips`). Quem apaga linhas com ficheiros apaga também os
ficheiros, com `StoredFiles.DeleteAsync` (as foreign keys só apagam as linhas).

Privacidade: `TripAccess` (`VisiblePeople`, `VisiblePosts`, `VisibleTrips`, `TrustsMeAsync`) é a única regra de quem vê perfis e
viagens públicas. Qualquer consulta nova a viagens ou publicações de outras pessoas tem de passar
por aí. Os seguidores aceites (`Follow.IsApproved`) já entram nessa regra; um
pedido por aceitar não dá acesso a nada. Seguir não torna ninguém "de confiança" (`TrustsMeAsync`).

Os textos de `/terms` e `/privacy` (`Triply.Web/Components/Pages`) descrevem o que a app faz. Se uma
entrega mudar os dados guardados, os cookies ou os serviços externos, atualiza o texto e a data.

**Fase 3 (rede social): concluída.** Feitas as publicações com fotografias (`Post`, `PostMedia`,
`PostService`), no feed (`FeedItemDto`: viagem ou publicação) e no perfil. Uma `PostMedia` sem `PostId`
é um rascunho: só o autor a vê e é apagada ao fim de 24 horas. Feitos também os seguidores
(`Follow`, `FollowService`). E os guardados (`SavedPost`, `SavedTrip`), que só a
própria pessoa vê. Ficaram por fazer, da secção 4.1: editar publicações, vídeos, localização e partilhas.
Bloqueios e denúncias são da fase 7.

**Fase 4 (viagens): concluída**, por partes (decisão do utilizador). Feita a entidade `Trip` (`TripService`,
`/api/trips`), que substituiu as entradas de férias, e a fotografia de capa (`/api/trips/{id}/cover`). Os dias e as
atividades já estão em tabelas (`TripDay`, `TripActivity`). O alojamento também: uma tabela só
(`TripAccommodation`) que junta a reserva e o ponto no mapa do mesmo hotel (decisão do utilizador). As outras
reservas estão em `TripBooking`. As tarefas estão em `TripTask`, com prazo e
responsável opcionais. Já não há JSON no plano.

**Fase 5 (despesas): concluída.** Feitas as despesas (`TripExpense`) e o orçamento por categoria (`TripBudget`), no
`TripExpenseService` (`/api/trips/{id}/expenses` e `/budget/{category}`). Decisões do utilizador: cada despesa
grava-se logo, sem o botão "Guardar"; guarda o valor e a moeda originais, com a taxa do dia da
despesa já preenchida, que se pode mudar; e diz quem pagou. Feitas também as contas do grupo (`GroupAccounts`, `TripPayment`): partes iguais
por quem se escolher, reservas e alojamento incluídos, e registo de pagamentos. Só entram pessoas com conta. As
taxas vêm do Frankfurter (decisão do utilizador), só através de `IExchangeRates`: pede-as o servidor, com moedas e datas e mais
nada, e se falhar a taxa escreve-se à mão. Uma taxa gravada nunca muda sozinha.

**Aspeto (dezembro de 2026):** cartazes de viagem (decisão do utilizador, secção 7 da especificação). As cores e a letra
estão nas variáveis do `app.css`. Uma parte da página é um `.card`: um traço em cima, sem caixa, sombra nem cantos
redondos. Não voltar a cartões, etiquetas em cápsula nem grelhas de números. Abre sempre claro; o fundo escuro liga-se
nas Definições e fica no cookie `triply.theme`, que o `App.razor` lê.

Já existe e não deve ser duplicado:

- O cartaz de uma viagem é sempre o componente `TripPoster`: a capa ou, sem ela, uma das oito paisagens
  (`wwwroot/posters`). `Trip.Landscape` a null é automática: quem decide é o `Landscapes.For` (`Triply.Application`).
- `Trip` tem os dados da viagem. O plano lê-se e guarda-se só pelo `TripPlans`, que junta as tabelas
  num `VacationPlanDto`. `VacationPlan` só tem a forma de deslocação e a data de que sai a versão.
- Só quem está na viagem pode ficar com uma tarefa (`TripTask.AssignedToId`). Quem sai ou apaga a conta deixa-as sem
  responsável; ao guardar, um responsável que já não está na viagem é ignorado, sem erro.
- O gasto total é `TripExpensesDto.SpentByCategory(plan)`: despesas, reservas e alojamento. Não copies custos de
  reservas para despesas. Uma despesa noutra moeda e sem taxa não conta (`TripExpense.AmountIn`), e mudar a moeda
  da viagem apaga as taxas. Quem só vê a viagem por ser pública não recebe descrições, dias nem quem pagou.
- `PaidById`, `SplitBetween` e `TripPayment.FromId/ToId` não têm foreign key de propósito: uma conta apagada fica nas
  contas como "Conta apagada", para os saldos dos outros não mudarem. As pessoas passam sempre pelo `TripPeople`. Uma
  viagem com pagamentos não pode mudar de moeda.
- Os locais do mapa são atividades (decisão do utilizador): não criar outra lista. Uma atividade pode não ter
  dia, hora nem sítio no mapa (`HasLocation`).
- O alojamento vai em `VacationPlanDto.Places`, com `Kind = Lodging` (`plan.Lodgings`), e não há um tipo de
  reserva "alojamento". Quem só vê a viagem por ser pública não recebe a referência nem a morada.
- O botão "Guardar" grava o plano inteiro, com uma só versão (decisão do utilizador). Quem muda o plano ou as
  datas bloqueia primeiro a viagem (`LockTripAsync`), dentro de uma transação.
- `CalendarEvent` é só para as entradas que não são viagens. No calendário, uma viagem aparece como
  `EventType.Vacation` e desconta dias de férias: o `CalendarService` junta as duas tabelas. Marcar férias no
  calendário cria uma viagem (decisão do utilizador).
- Os valores do plano estão na moeda da viagem (`Trip.Currency`). Mostra-os com `Display.Money(valor, moeda)`.
- `TripLike` e `TripComment` são os gostos e comentários das viagens; `PostLike` e `PostComment`, os das
  publicações. Na interface, os dois usam o mesmo componente (`PostReactions`).

## Regras obrigatórias (resumo da secção 17)

- Interface, documentação e comentários em português europeu (PT-PT). Os identificadores
  técnicos ficam em inglês. Ainda há comentários antigos em inglês: traduz os de cada ficheiro
  quando lhe mexeres.
- Usar só APIs reais do .NET 10 e versões NuGet compatíveis entre si. As versões estão todas em
  `Directory.Packages.props`.
- Não assumir que algo funciona: compilar e correr os testes antes de dar uma entrega como feita.
- Não expor entidades EF nos endpoints. Usar sempre DTOs (em `Triply.Application/Dtos.cs`).
- Não pôr lógica de negócio na UI, nem segredos no código.
- Gerar as migrations com o EF Core e nunca escrevê-las à mão:

  ```
  dotnet ef migrations add Nome -p src/Triply.Infrastructure -s src/Triply.Api -o Persistence/Migrations
  ```

- Não alterar decisões de arquitetura sem explicar porquê. Nas decisões importantes,
  apresentar as alternativas e recomendar uma.
- No fim de cada entrega, apresentar:
  - os ficheiros criados;
  - os ficheiros alterados;
  - os comandos para executar;
  - como testar;
  - o que ficou pendente;
  - a próxima entrega proposta.

## Notas práticas deste repositório

- Portas em desenvolvimento: Web em http://localhost:5180 e API em http://localhost:5181. O
  PostgreSQL e a caixa de correio (http://localhost:8025) arrancam com
  `docker compose --profile dev up -d postgres mailpit`; o script `scripts/dev.ps1` arranca tudo.
- Os testes de integração (`tests/Triply.IntegrationTests`) usam Testcontainers e precisam do
  Docker a correr. Os unitários (`tests/Triply.UnitTests`, com bUnit) não.
- Componentes interativos a correr no servidor não conseguem definir cookies no browser. Tudo o
  que muda a sessão (login, registo, mudar password, logout) é uma página estática no
  `Triply.Web` ou um POST simples.
- A pasta `.claude/` tem configuração local e credenciais de teste. Nunca entra nos commits.
- Com o servidor de preview a correr, compila com `--artifacts-path <scratchpad>/build`,
  porque o servidor bloqueia `bin/Debug`.
