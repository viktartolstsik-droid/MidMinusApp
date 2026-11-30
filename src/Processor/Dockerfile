# Build context is the repository root, so shared projects under src/ can be copied in later.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Contracts/Contracts.csproj src/Contracts/
COPY src/Processor/Processor.csproj src/Processor/
RUN dotnet restore src/Processor/Processor.csproj
COPY src/Contracts/ src/Contracts/
COPY src/Processor/ src/Processor/
RUN dotnet publish src/Processor/Processor.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Processor.dll"]
