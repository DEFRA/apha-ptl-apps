# syntax=docker/dockerfile:1

# ---- Build stage ----
FROM mcr.microsoft.com/dotnet/sdk:10.0-alpine3.24 AS build
WORKDIR /src

# PTL.InternalWeb references the shared PTL.ApiClient library and PTL.Auth.Entra (Entra ID
# OpenID Connect authentication), so their .csproj files must be copied here too - otherwise
# restore fails on the ProjectReference and the cache layer below is never invalidated when
# either dependency changes.
COPY ["Directory.Build.props", "./"]
COPY ["src/PTL.InternalWeb/PTL.InternalWeb.csproj", "src/PTL.InternalWeb/"]
COPY ["src/PTL.ApiClient/PTL.ApiClient.csproj", "src/PTL.ApiClient/"]
COPY ["src/PTL.Auth.Entra/PTL.Auth.Entra.csproj", "src/PTL.Auth.Entra/"]
COPY ["src/PTL.Core/PTL.Core.csproj", "src/PTL.Core/"]
COPY ["src/PTL.Contracts/PTL.Contracts.csproj", "src/PTL.Contracts/"]
COPY ["src/PTL.Common/PTL.Common.csproj", "src/PTL.Common/"]
COPY ["src/PTL.SharedUI/PTL.SharedUI.csproj", "src/PTL.SharedUI/"]

RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet restore "src/PTL.InternalWeb/PTL.InternalWeb.csproj"

COPY . .
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish "src/PTL.InternalWeb/PTL.InternalWeb.csproj" -c Release -o /app/publish \
    --no-restore /p:UseAppHost=false

# ---- Runtime stage ----
# Defra's .NET parent image (https://github.com/DEFRA/defra-docker-dotnetcore): Alpine, non-root `dotnet` user,
# and Defra's internal CA certificates. The version is written out here, not in an ARG, so Dependabot can bump it.
FROM defradigital/dotnetcore:2.1.11-dotnet10.0 AS final
ENV TZ="Europe/London"
# Must match the ECS task definition's containerPort (and ALB target group
# port, if fronted by one) - coordinate any change here with infra.
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false

USER root

# The en-GB culture needs ICU, which the Alpine image leaves out (it defaults to invariant globalization).
# tzdata provides the time zone data.
# apk upgrade picks up OS security fixes (e.g. busybox) that the parent image has not been rebuilt with yet (the Trivy scan fails the build on fixable High findings).
RUN apk upgrade --no-cache \
    && apk add --no-cache icu-libs tzdata

# FortiGate egress performs TLS inspection on outbound calls to Entra ID - without trusting its
# inspection CA, the OIDC handler's metadata/JWKS fetch fails with PartialChain. The parent image only trusts
# Defra's internal CA and Zscaler, not this one. The certificates are PEM files named *.crt (written by the
# install-fortigate-ca action); update-ca-certificates ignores other names.
COPY --chmod=0644 ["build/certs/fortigate-root-ca.crt", "build/certs/fortigate-ca.crt", "/usr/local/share/ca-certificates/"]
RUN update-ca-certificates

# Root-owned and read-only, so a compromised process cannot change its own application files.
WORKDIR /app
COPY --from=build --chown=root:root /app/publish ./
RUN chmod -R a-w /app

USER dotnet
ENTRYPOINT ["dotnet", "PTL.InternalWeb.dll"]
