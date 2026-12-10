FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY samples/ samples/
COPY src/Atlas.Core/ src/Atlas.Core/
COPY src/Atlas.Api/ src/Atlas.Api/
RUN dotnet publish src/Atlas.Api/Atlas.Api.csproj -c Release -o /app

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
USER app
ENTRYPOINT ["dotnet", "Atlas.Api.dll"]
