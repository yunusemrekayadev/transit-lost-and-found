FROM mcr.microsoft.com/dotnet/sdk:10.0 AS dependencies
WORKDIR /source
COPY src/TransitDesk/TransitDesk.csproj src/TransitDesk/packages.lock.json src/TransitDesk/
COPY tests/TransitDesk.Tests/TransitDesk.Tests.csproj tests/TransitDesk.Tests/packages.lock.json tests/TransitDesk.Tests/
RUN dotnet restore tests/TransitDesk.Tests --locked-mode
COPY . .

FROM dependencies AS verify
RUN dotnet build tests/TransitDesk.Tests --configuration Release --no-restore

FROM dependencies AS build
RUN dotnet publish src/TransitDesk --configuration Release --no-restore --output /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
RUN mkdir -p /keys && chown "$APP_UID" /keys
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TransitDesk.dll"]
