# Build context is the repository root, so shared projects under src/ can be copied in later.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY src/Notification/Notification.csproj src/Notification/
RUN dotnet restore src/Notification/Notification.csproj
COPY src/Notification/ src/Notification/
RUN dotnet publish src/Notification/Notification.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /app .
USER $APP_UID
ENTRYPOINT ["dotnet", "Notification.dll"]
