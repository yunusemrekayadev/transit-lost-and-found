FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd AS dependencies
WORKDIR /source
COPY . .
RUN dotnet restore tests/TransitDesk.Tests --locked-mode

FROM dependencies AS verify
RUN dotnet build tests/TransitDesk.Tests --configuration Release --no-restore

FROM dependencies AS build
RUN dotnet publish src/TransitDesk --configuration Release --no-restore --output /out

FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7 AS runtime
WORKDIR /app
RUN mkdir -p /keys && chown "$APP_UID" /keys
COPY --from=build /out .
ENV ASPNETCORE_HTTP_PORTS=8080
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "TransitDesk.dll"]
