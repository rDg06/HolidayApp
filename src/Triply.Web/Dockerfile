# Triply.Web (Blazor Web App + WebAssembly): compilação em duas fases.
# Construir a partir da raiz do repositório: docker build -f src/Triply.Web/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /source

COPY Directory.Build.props Directory.Packages.props ./
COPY src/Triply.Domain/Triply.Domain.csproj src/Triply.Domain/
COPY src/Triply.Application/Triply.Application.csproj src/Triply.Application/
COPY src/Triply.Web.Client/Triply.Web.Client.csproj src/Triply.Web.Client/
COPY src/Triply.Web/Triply.Web.csproj src/Triply.Web/
RUN dotnet restore src/Triply.Web/Triply.Web.csproj

COPY src/ src/
RUN dotnet publish src/Triply.Web/Triply.Web.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "Triply.Web.dll"]
