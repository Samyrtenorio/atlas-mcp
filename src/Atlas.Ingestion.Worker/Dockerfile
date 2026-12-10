FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY samples/ samples/
COPY src/Atlas.Core/ src/Atlas.Core/
COPY src/Atlas.Ingestion.Worker/ src/Atlas.Ingestion.Worker/
RUN dotnet publish src/Atlas.Ingestion.Worker/Atlas.Ingestion.Worker.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
USER app
ENTRYPOINT ["dotnet", "Atlas.Ingestion.Worker.dll"]
