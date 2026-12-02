# Build context is the repository root, so shared projects under src/ can be copied in later.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/GraphQL/GraphQL.csproj src/GraphQL/
RUN dotnet restore src/GraphQL/GraphQL.csproj
COPY src/GraphQL/ src/GraphQL/
RUN dotnet publish src/GraphQL/GraphQL.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "GraphQL.dll"]
