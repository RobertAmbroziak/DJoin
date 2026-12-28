# API only. The frontend is deployed separately to Azure Static Web Apps.
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY server/DJoin.Api/DJoin.Api.csproj ./
RUN dotnet restore
COPY server/DJoin.Api/ ./
RUN dotnet publish -c Release -o /out --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:10.0
WORKDIR /app
COPY --from=build /out ./
RUN mkdir -p /app/keys && chown $APP_UID:$APP_UID /app/keys
ENV ASPNETCORE_ENVIRONMENT=Production \
    ASPNETCORE_HTTP_PORTS=8080 \
    DOTNET_gcServer=0
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "DJoin.Api.dll"]
