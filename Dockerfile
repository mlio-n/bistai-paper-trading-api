FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY BistaiPaperTrading.slnx ./
COPY src/BistaiPaperTrading.Domain/BistaiPaperTrading.Domain.csproj src/BistaiPaperTrading.Domain/
COPY src/BistaiPaperTrading.Application/BistaiPaperTrading.Application.csproj src/BistaiPaperTrading.Application/
COPY src/BistaiPaperTrading.Infrastructure/BistaiPaperTrading.Infrastructure.csproj src/BistaiPaperTrading.Infrastructure/
COPY src/BistaiPaperTrading.Api/BistaiPaperTrading.Api.csproj src/BistaiPaperTrading.Api/
COPY tests/BistaiPaperTrading.IntegrationTests/BistaiPaperTrading.IntegrationTests.csproj tests/BistaiPaperTrading.IntegrationTests/

RUN dotnet restore

COPY . .
RUN dotnet publish src/BistaiPaperTrading.Api/BistaiPaperTrading.Api.csproj -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080

COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "BistaiPaperTrading.Api.dll"]
