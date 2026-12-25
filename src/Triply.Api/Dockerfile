# Triply.Api: compilação em duas fases (SDK para compilar, runtime ASP.NET para correr).
# Construir a partir da raiz do repositório: docker build -f src/Triply.Api/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

# Primeiro só os ficheiros de projeto: o restore fica em cache enquanto as dependências não mudam
COPY Directory.Build.props Directory.Packages.props ./
COPY src/Triply.Domain/Triply.Domain.csproj src/Triply.Domain/
COPY src/Triply.Application/Triply.Application.csproj src/Triply.Application/
COPY src/Triply.Infrastructure/Triply.Infrastructure.csproj src/Triply.Infrastructure/
COPY src/Triply.Api/Triply.Api.csproj src/Triply.Api/
RUN dotnet restore src/Triply.Api/Triply.Api.csproj

COPY src/ src/
RUN dotnet publish src/Triply.Api/Triply.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
# Ficheiros enviados (fotografias): o volume herda desta pasta o dono, que é o utilizador sem privilégios
RUN mkdir -p /data/uploads && chown $APP_UID /data/uploads
# Utilizador sem privilégios (já existe na imagem oficial)
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Triply.Api.dll"]
