FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY samples/ samples/
COPY src/Atlas.Core/ src/Atlas.Core/
COPY src/Atlas.Mcp/ src/Atlas.Mcp/
RUN dotnet publish src/Atlas.Mcp/Atlas.Mcp.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
USER app
ENTRYPOINT ["dotnet", "Atlas.Mcp.dll"]
