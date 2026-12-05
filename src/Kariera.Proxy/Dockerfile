# Build from the repository root: docker build -f src/Kariera.Proxy/Dockerfile .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Kariera.Contracts src/Kariera.Contracts
COPY src/Kariera.Signing src/Kariera.Signing
COPY src/Kariera.Proxy src/Kariera.Proxy
RUN dotnet publish src/Kariera.Proxy/Kariera.Proxy.csproj -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080 DB_PATH=/data/kariera.db LICENSE_MODE=mock
EXPOSE 8080
ENTRYPOINT ["dotnet", "Kariera.Proxy.dll"]
