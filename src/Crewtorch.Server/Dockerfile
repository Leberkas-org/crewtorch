FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0-alpine AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Crewtorch.Core/*.csproj src/Crewtorch.Core/
COPY src/Crewtorch.Protocol/*.csproj src/Crewtorch.Protocol/
COPY src/Crewtorch.Server/*.csproj src/Crewtorch.Server/
RUN dotnet restore src/Crewtorch.Server
COPY src/Crewtorch.Core src/Crewtorch.Core
COPY src/Crewtorch.Protocol src/Crewtorch.Protocol
COPY src/Crewtorch.Server src/Crewtorch.Server
ARG VERSION=0.0.0
ARG SOURCE
RUN dotnet publish src/Crewtorch.Server --no-restore -c Release -o /app -p:UseAppHost=false -p:Version=$VERSION -p:SourceAddress=$SOURCE

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine
WORKDIR /app
COPY --from=build /app .
# The release build writes the notices. Without them there is only the licence.
COPY LICENSE NOTICES.tx[t] ./
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=15s --timeout=10s --start-period=30s --start-interval=1s CMD wget -qO- http://127.0.0.1:8080/health || exit 1
ENTRYPOINT ["dotnet", "Crewtorch.Server.dll"]
