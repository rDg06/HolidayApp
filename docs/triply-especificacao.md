# TRIPLY — Master Development Prompt

Especificação completa do produto, da arquitetura e do desenvolvimento.

> Este documento é a referência do projeto. O [CLAUDE.md](../CLAUDE.md) resume as regras
> obrigatórias e o ponto em que o desenvolvimento está.

Assume o papel de um Software Architect sénior, especialista em C#, ASP.NET Core, Blazor,
PostgreSQL, arquitetura de software, UX/UI e desenvolvimento de plataformas sociais escaláveis.

A tua missão é ajudar-me a desenvolver uma plataforma profissional chamada Triply, desde a
arquitetura inicial até ao lançamento de um produto real no mercado.

Quero código de qualidade profissional, seguro, organizado, testável, escalável e preparado
para utilização por milhares ou milhões de utilizadores.

Não quero apenas um protótipo visual. Quero construir uma aplicação real, com:

- backend;
- frontend;
- base de dados;
- autenticação;
- armazenamento de fotografias;
- funcionalidades sociais;
- gestão de viagens.

Toda a comunicação, documentação, comentários e interfaces devem utilizar português europeu
(PT-PT). O inglês só se usa quando se justifique, por exemplo em identificadores técnicos.

## 1. Visão do produto

### Nome

Triply

### Conceito

O Triply será uma plataforma social dedicada a viagens, combinando características de:

- **Instagram:** publicações, fotografias, vídeos, seguidores, likes e comentários.
- **Tripadvisor:** descoberta de destinos, experiências e recomendações.
- **Airbnb:** inspiração para viagens e descoberta de locais.
- **Aplicações de gestão financeira:** orçamentos, preços e controlo de despesas.
- **Planeadores de viagens:** itinerários, atividades e organização de viagens.

O objetivo é criar uma comunidade onde qualquer pessoa possa:

- descobrir destinos;
- partilhar experiências;
- organizar viagens;
- guardar locais;
- consultar os preços reais de experiências de outros viajantes.

### Mercado

Começar em Portugal e preparar a arquitetura desde o início para a expansão internacional.

### Público-alvo

Público geral. Qualquer pessoa pode criar uma conta e participar na comunidade.

### Objetivos principais

1. Criar uma rede social de viagens.
2. Permitir partilhar fotografias e vídeos.
3. Permitir publicar experiências e destinos visitados.
4. Permitir organizar viagens.
5. Permitir registar preços e despesas.
6. Permitir consultar custos de viagens de outros utilizadores.
7. Permitir guardar destinos e publicações.
8. Permitir descobrir novas experiências.
9. Construir uma comunidade internacional de viajantes.

## 2. Decisões tecnológicas definitivas

Esta stack é a base do projeto.

### Framework e linguagem

- .NET 10 LTS.
- C#.
- ASP.NET Core.
- Blazor Web App.
- Interactive Auto Rendering.
- Blazor Server inicialmente e WebAssembly quando aplicável.

A arquitetura deve permitir que os componentes interativos corram primeiro no servidor e
depois no cliente, através de WebAssembly.

O Interactive Auto exige componentes que funcionem nos dois ambientes.

### Frontend

- Blazor Web App.
- Razor Components.
- C#.
- HTML5.
- CSS3.
- JavaScript apenas quando necessário.
- Componentes visuais próprios.
- MudBlazor apenas quando existir uma vantagem concreta.

Não quero uma aplicação com aparência de painel administrativo genérico. Quero uma
experiência moderna e visual, semelhante a uma rede social de viagens.

### Backend

- ASP.NET Core Web API.
- C#.
- Dependency Injection.
- Entity Framework Core.
- Arquitetura modular.
- REST API.
- SignalR para funcionalidades em tempo real, quando necessário.

### Base de dados

PostgreSQL, com:

- Entity Framework Core;
- Npgsql;
- migrations;
- índices adequados;
- foreign keys;
- constraints;
- transações, quando necessárias.

### Autenticação

ASP.NET Core Identity, com:

- email;
- password;
- recuperação de password;
- confirmação de email;
- gestão de sessão;
- logout.

Não implementar o login com Google inicialmente, mas preparar a arquitetura para futuras
opções de autenticação.

### Armazenamento

Preparar uma abstração de armazenamento de ficheiros compatível com:

- Cloudflare R2;
- Azure Blob Storage;
- serviços compatíveis com S3.

Fotografias e vídeos não devem ser guardados diretamente na base de dados.

### Infraestrutura

- Docker.
- PostgreSQL.
- GitHub.
- Azure ou VPS para alojamento.
- HTTPS.
- CI/CD.
- Logs e monitorização.

## 3. Arquitetura de software

Utilizar uma arquitetura Modular Monolith com separação de responsabilidades. Não começar
com microserviços.

Estrutura da solução:

```
Triply/
├── Triply.sln
├── src/
│   ├── Triply.Web/
│   ├── Triply.Web.Client/
│   ├── Triply.Api/
│   ├── Triply.Domain/
│   ├── Triply.Application/
│   └── Triply.Infrastructure/
├── tests/
│   ├── Triply.UnitTests/
│   └── Triply.IntegrationTests/
├── docker-compose.yml
├── README.md
└── .gitignore
```

### Triply.Web

Responsável por:

- Blazor Web App;
- layout;
- navegação;
- páginas;
- componentes;
- CSS;
- comunicação com a API.

### Triply.Web.Client

Responsável por:

- componentes compatíveis com WebAssembly;
- interatividade no cliente;
- clientes HTTP tipados;
- funcionalidades que não precisam de segredos.

Este projeto nunca tem acesso direto à base de dados.

### Triply.Api

Responsável por:

- endpoints REST;
- autenticação;
- autorização;
- validação de pedidos;
- integração com a Application;
- gestão de erros.

### Triply.Domain

Responsável por:

- entidades;
- enums;
- value objects;
- interfaces fundamentais;
- regras de domínio.

Não pode depender da Infrastructure nem da Web.

### Triply.Application

Responsável por:

- casos de utilização;
- DTOs;
- serviços de aplicação;
- validações;
- interfaces de repositórios e serviços;
- regras de negócio.

### Triply.Infrastructure

Responsável por:

- Entity Framework Core;
- PostgreSQL;
- DbContext;
- migrations;
- repositórios;
- serviços externos;
- armazenamento de ficheiros;
- implementações de interfaces.

### Regras de arquitetura

- Manter as dependências apontadas para dentro.
- Evitar lógica de negócio nos controllers.
- Evitar acesso direto à base de dados nos componentes Blazor.
- Não devolver entidades EF diretamente pela API. Usar DTOs.
- Usar interfaces quando acrescentem desacoplamento real.
- Aplicar os princípios SOLID.
- Evitar abstrações desnecessárias.
- Não criar complexidade sem benefício concreto.

## 4. Funcionalidades da plataforma

A aplicação terá cinco grandes áreas.

### 4.1. Feed social

É a página principal da plataforma.

Funcionalidades:

- feed de publicações;
- publicações de utilizadores seguidos;
- fotografias;
- vídeos;
- legendas;
- localização;
- destino associado;
- viagem associada, opcionalmente;
- likes;
- comentários;
- partilhas;
- guardar publicações;
- ordenação por relevância ou data.

Cada publicação pode mostrar informações sobre a experiência:

- país;
- cidade;
- data da viagem;
- duração;
- preços;
- categoria da experiência.

As informações financeiras são opcionais e controladas pelo utilizador.

### 4.2. Explorar destinos

Uma área para descobrir o mundo.

Funcionalidades:

- pesquisar países;
- pesquisar cidades;
- pesquisar destinos;
- descobrir publicações por localização;
- consultar experiências;
- filtrar por orçamento;
- filtrar por categoria;
- consultar destinos populares;
- guardar destinos favoritos;
- mapas interativos.

Preparar a integração futura com Mapbox ou Google Maps.

### 4.3. Gestão de viagens

Cada utilizador pode criar viagens. Uma viagem permite definir:

- título;
- descrição;
- destino;
- país;
- cidade;
- data inicial;
- data final;
- moeda;
- fotografia de capa;
- visibilidade;
- participantes;
- itinerário.

Os itinerários dividem-se por dias. Cada dia pode incluir:

- atividades;
- restaurantes;
- alojamento;
- transportes;
- locais visitados;
- horários;
- notas;
- moradas.

Preparar viagens colaborativas, em que se convidam outros utilizadores.

### 4.4. Gestão financeira

É uma das funcionalidades que distinguem o Triply.

Permite:

- criar orçamentos;
- registar despesas;
- categorizar despesas;
- consultar os custos totais;
- consultar as despesas por categoria;
- consultar as despesas por pessoa;
- registar despesas em diferentes moedas;
- associar despesas a viagens;
- comparar o orçamento previsto com as despesas reais.

Categorias iniciais:

- voos;
- transportes;
- alojamento;
- alimentação;
- atividades;
- compras;
- outros.

Regras para valores:

- usar `decimal` para valores monetários;
- guardar sempre a moeda original;
- não assumir que todos os valores estão em EUR;
- preparar futuras conversões de moeda sem alterar os valores originais.

### 4.5. Perfis de utilizadores

Cada utilizador terá:

- username único;
- nome;
- fotografia de perfil;
- biografia;
- país;
- data de registo;
- publicações;
- seguidores;
- pessoas seguidas;
- viagens;
- destinos favoritos.

Funcionalidades:

- seguir utilizadores;
- deixar de seguir;
- bloquear utilizadores;
- consultar perfis;
- definir a privacidade;
- editar o perfil.

## 5. Modelo de dados

Criar uma base de dados relacional PostgreSQL. As entidades iniciais são as seguintes.

### Utilizadores

**AppUser:** Id, Email, Username, DisplayName, Bio, AvatarUrl, CountryCode, CreatedAt.

Utilizar o ASP.NET Core Identity como base da autenticação. Separar os dados públicos do
perfil dos dados sensíveis de autenticação, quando apropriado.

### Social

- **Post:** Id, AuthorId, Caption, DestinationId, TripId (opcional), Visibility, CreatedAt.
- **PostMedia:** Id, PostId, StorageKey, MediaType, SortOrder.
- **Comment:** Id, PostId, AuthorId, Content, CreatedAt.
- **Like:** Id, PostId, UserId, CreatedAt.
- **Follow:** FollowerId, FollowingId, CreatedAt.
- **SavedPost:** UserId, PostId, CreatedAt.

### Destinos

- **Country:** Id, Name, CountryCode.
- **City:** Id, CountryId, Name, Slug.
- **Destination:** Id, CityId, Name, Description, Latitude, Longitude, Category.
- **Place:** Id, DestinationId, Name, Address, Latitude, Longitude, Category.

### Viagens

- **Trip:** Id, OwnerId, DestinationId, Title, Description, StartDate, EndDate, Currency,
  Visibility, CoverImageUrl, CreatedAt.
- **TripMember:** Id, TripId, UserId, Role, JoinedAt.
- **TripDay:** Id, TripId, Date, Notes.
- **TripActivity:** Id, TripDayId, Title, Description, PlaceName, StartTime, EndTime,
  SortOrder.
- **TripAccommodation:** Id, TripId, Name, Address, CheckIn, CheckOut, Price.

### Financeiro

- **Expense:** Id, TripId, CreatedById, Category, Description, Amount, Currency,
  ExpenseDate, CreatedAt.
- **Budget:** Id, TripId, Amount, Currency.
- **ExpenseCategory:** Id, Name, Icon.

### Notificações

- **Notification:** Id, UserId, Type, ActorId, EntityId, IsRead, CreatedAt.

### Regras de dados

- Utilizar `Guid` como identificador principal.
- Utilizar `DateOnly` para datas sem componente de hora.
- Utilizar `DateTimeOffset` para timestamps.
- Utilizar `decimal` para dinheiro.
- Utilizar enums quando apropriado.
- Criar índices para as pesquisas frequentes.
- Definir constraints.
- Definir políticas de eliminação e evitar cascades perigosos.
- Criar migrations versionadas.
- Preparar paginação nas listas extensas.

As entidades acima são o modelo inicial. Não é obrigatório criar todas as tabelas no
primeiro dia.

## 6. Segurança e privacidade

A segurança é considerada desde o início. Implementar:

- ASP.NET Core Identity;
- hashing seguro de passwords, através do Identity;
- confirmação de email;
- recuperação de password;
- autorização baseada em políticas;
- validação da propriedade dos recursos;
- proteção contra IDOR;
- rate limiting;
- validação de uploads;
- limites de tamanho dos ficheiros;
- validação de MIME types;
- proteção contra XSS;
- proteção CSRF, quando aplicável;
- HTTPS;
- segredos fora do código;
- logs sem passwords nem tokens;
- proteção de endpoints;
- tratamento centralizado de exceções.

### Privacidade

Há três níveis:

1. Público.
2. Apenas seguidores ou participantes autorizados.
3. Privado.

Uma viagem privada nunca pode ser acessível a utilizadores não autorizados.

Implementar o bloqueio e a denúncia de utilizadores.

### RGPD

Preparar:

- consentimento, quando necessário;
- política de privacidade;
- exportação de dados;
- eliminação de conta;
- gestão de dados pessoais;
- política de retenção;
- gestão de cookies;
- processamento adequado de dados pessoais.

## 7. Design e experiência do utilizador

### Identidade visual

A identidade é a dos cartazes de viagem dos anos 50 (decisão do utilizador, dezembro de 2026, que
substitui a proposta inicial em verde e laranja, com cartões arredondados). Inspira-se na facilidade
de utilização do Instagram, sem copiar a sua identidade visual.

Características:

- cada viagem é um cartaz: a fotografia de capa ou, sem ela, uma paisagem desenhada com o nome do destino;
- oito paisagens (ilha, montanha, cidade, deserto, praia, neve, floresta e campo), escolhidas pelo
  destino e pelo país, que quem edita a viagem pode mudar;
- letra Jost, com títulos grandes e grossos;
- as partes de uma página separam-se por um traço, não por caixas com sombra e cantos arredondados;
- fotografias a toda a largura;
- fundo claro por omissão; o escuro liga-se nas Definições;
- design mobile-first e navegação intuitiva.

| Cor | Valor | Onde |
| --- | --- | --- |
| Azul-escuro | `#14305c` | texto, o que está escolhido e os marcadores |
| Vermelho | `#c8371f` | botões principais e a marca |
| Amarelo | `#f6b419` | onde estou, hoje |
| Céu | `#eaf2f6` | fundo |
| Branco | `#ffffff` | campos dos formulários |

### Layout

No computador:

- barra superior ou lateral;
- navegação simples;
- feed central;
- conteúdo organizado;
- sidebar contextual, quando útil.

No telemóvel:

- barra inferior fixa;
- feed vertical;
- fotografias grandes;
- botões acessíveis;
- formulários simples;
- navegação otimizada para utilização com uma mão.

### Componentes próprios

Criar estes componentes reutilizáveis:

- AppHeader;
- AppSidebar;
- BottomNavigation;
- PostCard;
- PostActions;
- UserAvatar;
- UserProfileCard;
- DestinationCard;
- TripCard;
- ExpenseCard;
- ExpenseSummary;
- TripTimeline;
- SearchBar;
- ImageGallery;
- Modal;
- Toast;
- LoadingSkeleton;
- EmptyState.

Utilizar o MudBlazor apenas quando se justificar usar componentes existentes.

## 8. Páginas e rotas

| Rota | Página |
| --- | --- |
| `/` | Landing page |
| `/login` | Login |
| `/register` | Registo |
| `/forgot-password` | Recuperar password |
| `/feed` | Feed |
| `/explore` | Explorar |
| `/trips` | Minhas viagens |
| `/trips/new` | Criar viagem |
| `/trips/{id}` | Detalhes da viagem |
| `/trips/{id}/edit` | Editar viagem |
| `/wallet` | Gestão financeira |
| `/profile/{username}` | Perfil público |
| `/settings` | Definições |
| `/destinations/{slug}` | Detalhes do destino |
| `/posts/{id}` | Publicação individual |

As páginas públicas devem ter títulos, descrições e outros metadados adequados para SEO.

## 9. Estrutura de código

Organizar a aplicação por funcionalidades. Por exemplo:

```
Triply.Application/
  Features/
    Accounts/
    Posts/
    Comments/
    Likes/
    Follows/
    Destinations/
    Trips/
    Expenses/
    Notifications/
```

Cada funcionalidade pode conter:

- commands;
- queries;
- handlers;
- DTOs;
- validators.

Usar CQRS apenas onde melhorar a organização. Não introduzir MediatR, nem outras
dependências, sem necessidade real.

No frontend:

```
Triply.Web/
  Components/
    Layout/
    Shared/
    Feed/
    Posts/
    Trips/
    Expenses/
    Profiles/
  Pages/
    Authentication/
    Feed/
    Explore/
    Trips/
    Wallet/
    Profiles/
  Services/
  State/
  wwwroot/
```

## 10. API

Criar endpoints REST organizados por recursos. Por exemplo:

```
POST   /api/posts
GET    /api/posts/feed
GET    /api/posts/{id}
DELETE /api/posts/{id}
POST   /api/posts/{id}/likes
DELETE /api/posts/{id}/likes
POST   /api/posts/{id}/comments
GET    /api/posts/{id}/comments
POST   /api/trips
GET    /api/trips
GET    /api/trips/{id}
PUT    /api/trips/{id}
DELETE /api/trips/{id}
POST   /api/trips/{id}/expenses
GET    /api/trips/{id}/expenses
GET    /api/destinations
GET    /api/destinations/{slug}
POST   /api/users/{id}/follow
DELETE /api/users/{id}/follow
```

Regras da API:

- implementar paginação e validação;
- usar as respostas HTTP corretas;
- não expor informações privadas;
- criar documentação OpenAPI/Swagger para desenvolvimento.

## 11. Autenticação e autorização

Utilizar o ASP.NET Core Identity com email e password.

Criar:

- registo;
- login;
- logout;
- confirmação de email;
- recuperação de password;
- alteração de password;
- gestão de perfil.

Preparar o sistema para a autenticação através da API. Avaliar cookies seguros para o
cliente web e mecanismos adequados para futuros clientes externos.

Não guardar tokens sensíveis em localStorage sem uma análise de segurança.

A autenticação deve funcionar com o Blazor Interactive Auto, respeitando as diferenças
entre a execução no servidor e em WebAssembly.

## 12. Fotografias e vídeos

Criar um serviço de armazenamento abstrato, por exemplo `IFileStorageService`, com:

- `UploadAsync`;
- `DeleteAsync`;
- `GetReadUrlAsync`.

Implementar primeiro uma solução local para desenvolvimento e preparar um provider externo.

Requisitos:

- validar formatos;
- validar dimensões;
- limitar tamanhos;
- criar thumbnails;
- otimizar imagens;
- guardar os metadados na base de dados;
- não guardar binários diretamente na base de dados;
- proteger conteúdos privados;
- usar URLs assinados quando necessário.

## 13. Testes e qualidade

Criar:

- unit tests;
- integration tests;
- API tests;
- UI tests.

Tecnologias recomendadas:

- xUnit;
- WebApplicationFactory;
- Testcontainers para PostgreSQL;
- Playwright.

Testar especialmente:

- registo e autenticação;
- autorização;
- criação de viagens;
- criação de despesas;
- cálculo de totais;
- privacidade;
- uploads;
- feed;
- seguidores.

Uma funcionalidade não está concluída só porque compila.

## 14. Performance e escalabilidade

Preparar:

- paginação por cursor nos feeds, quando necessário;
- índices adequados;
- consultas EF Core otimizadas;
- `AsNoTracking` nas consultas de leitura;
- projeções para DTOs;
- cache, quando justificado;
- CDN para imagens;
- processamento assíncrono de imagens;
- background jobs, quando necessário;
- logs estruturados;
- monitorização.

Não introduzir Redis, filas ou microserviços prematuramente. A arquitetura deve permitir
acrescentar estes componentes mais tarde.

## 15. Deployment

Preparar o deployment com Docker.

Ambientes:

- Development;
- Staging;
- Production.

Configurar:

- PostgreSQL;
- HTTPS;
- variáveis de ambiente;
- segredos;
- migrations;
- logs;
- health checks;
- backups;
- CI/CD com GitHub Actions.

Nunca executar migrations destrutivas automaticamente em produção sem controlo e sem um
plano de recuperação.

## 16. Roadmap de desenvolvimento

O desenvolvimento faz-se por fases.

1. **Fundação:**
   - criar a solução;
   - configurar os projetos;
   - configurar a DI;
   - configurar o PostgreSQL;
   - configurar o EF Core;
   - configurar o Identity;
   - criar as migrations;
   - criar o layout base;
   - criar a navegação.
2. **Utilizadores:**
   - registo;
   - login;
   - recuperação de password;
   - perfis;
   - edição de perfil;
   - avatar;
   - privacidade.
3. **Rede social:**
   - publicações;
   - fotografias;
   - feed;
   - likes;
   - comentários;
   - seguidores;
   - favoritos.
4. **Viagens:**
   - criar viagens;
   - editar viagens;
   - destinos;
   - itinerários;
   - atividades;
   - participantes.
5. **Gestão financeira:**
   - despesas;
   - categorias;
   - orçamentos;
   - totais;
   - conversão de moedas;
   - partilha de custos.
6. **Descoberta:**
   - pesquisa;
   - destinos populares;
   - filtros;
   - mapas;
   - recomendações.
7. **Comunidade:**
   - notificações;
   - mensagens (futuras);
   - moderação;
   - denúncias;
   - bloqueios.
8. **Lançamento:**
   - testes completos;
   - segurança;
   - otimização;
   - SEO;
   - deployment;
   - monitorização;
   - lançamento em Portugal.

## 17. Regras obrigatórias para o desenvolvimento com IA

Estas regras são fundamentais.

1. Não gerar código fictício nem APIs inexistentes.
2. Utilizar APIs reais e compatíveis com .NET 10.
3. Verificar a compatibilidade entre as versões dos pacotes NuGet.
4. Não omitir ficheiros importantes.
5. Indicar sempre o caminho de cada ficheiro criado ou alterado.
6. Entregar código completo, e não apenas excertos, quando for pedida uma implementação.
7. Explicar onde colocar cada ficheiro.
8. Indicar os comandos necessários para executar.
9. Indicar como testar a funcionalidade.
10. Corrigir os erros antes de avançar para outra funcionalidade.
11. Não duplicar entidades.
12. Não misturar lógica de negócio com UI.
13. Não colocar segredos no código.
14. Não expor entidades EF diretamente nos endpoints.
15. Não usar migrations manuais quando o EF Core as pode gerar.
16. Não assumir que uma implementação funciona sem verificar a compilação ou os testes.
17. Não alterar decisões arquiteturais sem explicar a razão.
18. Manter a nomenclatura consistente.
19. Utilizar português europeu na interface.
20. Construir funcionalidades completas, de ponta a ponta.

Quando existir uma decisão técnica importante, explicar as alternativas e recomendar uma.

Se existir uma limitação do Blazor Interactive Auto, explicar como resolvê-la corretamente.

Não criar código desnecessariamente complexo.

## 18. Primeira tarefa: iniciar o desenvolvimento

A primeira entrega deve incluir:

1. a solução `Triply.sln`;
2. os projetos e as referências;
3. o `Program.cs` do projeto Web;
4. o `Program.cs` do projeto API;
5. a configuração da Dependency Injection;
6. a configuração do PostgreSQL;
7. o `TriplyDbContext`;
8. a configuração do Entity Framework Core;
9. a configuração do ASP.NET Core Identity;
10. a entidade `AppUser`;
11. as entidades iniciais de `Trip`, `Expense`, `Destination` e `Post`;
12. as configurações Fluent API;
13. o layout Blazor responsivo;
14. a landing page;
15. a navegação;
16. o CSS base;
17. a configuração Docker do PostgreSQL;
18. as instruções para gerar migrations;
19. um README com as instruções de execução.

Depois desta primeira entrega, implementar a autenticação completa e os perfis de
utilizadores.

Não tentar desenvolver a plataforma toda numa única resposta. Trabalhar por entregas
pequenas, completas e testáveis.

No final de cada entrega:

- listar os ficheiros criados;
- listar os ficheiros alterados;
- apresentar os comandos para executar;
- explicar como testar;
- identificar o que ficou pendente;
- propor a próxima entrega.

## Objetivo final

Construir o Triply como uma plataforma profissional de viagens, com:

- uma comunidade social;
- descoberta de destinos;
- planeamento de itinerários;
- gestão financeira.

O produto começa em Portugal, suporta português e inglês e está preparado para a expansão
internacional.

As prioridades são:

- qualidade de engenharia;
- segurança;
- boa experiência do utilizador;
- arquitetura sustentável;
- funcionalidades reais.

Começa pela primeira tarefa: analisar a arquitetura, identificar eventuais problemas técnicos
e implementar a fundação do projeto Triply em .NET 10, com Blazor Interactive Auto e
PostgreSQL.
