# syntax=docker/dockerfile:1

# ---- Build stage ----
FROM mcr.microsoft.com/dotnet/sdk:10.0-noble AS build
WORKDIR /src

# PTL.ExternalWeb references PTL.ApiClient, which references PTL.Contracts. It also references
# PTL.Auth.Cidm directly (CIDM OpenID Connect authentication).
# All referenced .csproj files must be copied before restore so transitive
# ProjectReference restores can resolve correctly and use cache invalidation.
COPY ["Directory.Build.props", "./"]
COPY ["src/PTL.ExternalWeb/PTL.ExternalWeb.csproj", "src/PTL.ExternalWeb/"]
COPY ["src/PTL.ApiClient/PTL.ApiClient.csproj", "src/PTL.ApiClient/"]
COPY ["src/PTL.Auth.Cidm/PTL.Auth.Cidm.csproj", "src/PTL.Auth.Cidm/"]
COPY ["src/PTL.Contracts/PTL.Contracts.csproj", "src/PTL.Contracts/"]
COPY ["src/PTL.Common/PTL.Common.csproj", "src/PTL.Common/"]
COPY ["src/PTL.SharedUI/PTL.SharedUI.csproj", "src/PTL.SharedUI/"]

RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet restore "src/PTL.ExternalWeb/PTL.ExternalWeb.csproj"

COPY . .
RUN --mount=type=cache,target=/root/.nuget/packages \
    dotnet publish "src/PTL.ExternalWeb/PTL.ExternalWeb.csproj" -c Release -o /app/publish \
    --no-restore /p:UseAppHost=false

# ---- Runtime stage ----
# Ubuntu 24.04 (noble) based, not Alpine: Playwright's Chromium needs glibc.
FROM mcr.microsoft.com/dotnet/aspnet:10.0-noble AS final
WORKDIR /app
# Must match the ECS task definition's containerPort (and ALB target group
# port, if fronted by one) - coordinate any change here with infra.
EXPOSE 8081
ENV ASPNETCORE_URLS=http://+:8081 \
    DOTNET_EnableDiagnostics=0 \
    PLAYWRIGHT_BROWSERS_PATH=/ms-playwright

# FortiGate egress performs TLS inspection on outbound calls to CIDM/Azure AD B2C (b2clogin.com) -
# without trusting its inspection CA, the OIDC handler's metadata/JWKS fetch fails with PartialChain. The
# certificates are PEM files named *.crt (written by the install-fortigate-ca action); update-ca-certificates
# ignores other names.
COPY --chmod=0644 ["build/certs/fortigate-root-ca.crt", "build/certs/fortigate-ca.crt", "/usr/local/share/ca-certificates/"]
RUN update-ca-certificates

# Playwright's headless Chromium generates external PDF reports. The browser and its OS libraries are
# installed at image build time so the app never attempts runtime downloads. The driver is copied on its
# own so this layer is only rebuilt when the Playwright version changes, not on every application change.
# fonts-liberation is metric-compatible with Arial, which the report CSS asks for; without it the PDF
# layout would differ from the Windows output. libatomic1 is needed by the driver's bundled Node.js,
# which has to run before `--with-deps` can install anything.
COPY --from=build ["/app/publish/.playwright", "/tmp/playwright-driver/"]
# apt-get upgrade picks up OS security fixes that the base image has not been rebuilt with yet (the Trivy scan fails the build on fixable High findings).
RUN apt-get update \
    && apt-get upgrade -y --no-install-recommends \
    && apt-get install -y --no-install-recommends fontconfig fonts-liberation libatomic1 \
    && /tmp/playwright-driver/node/linux-x64/node /tmp/playwright-driver/package/cli.js install --with-deps chromium \
    && chmod -R a+rX "${PLAYWRIGHT_BROWSERS_PATH}" \
    && fc-match Arial | grep -q "Liberation Sans" \
    && rm -rf /tmp/playwright-driver /var/lib/apt/lists/*

COPY --from=build /app/publish .

# Playwright's Node.js driver (in .playwright) is run by the app user, so it must be readable and executable by it.
RUN chmod -R a+rX /app/.playwright \
    && ls -ld /app /app/.playwright /app/.playwright/node/linux-x64 /app/.playwright/node/linux-x64/node

USER $APP_UID

# Fails the build if the browser cannot print a page as the non-root user; DEBUG logs the browser's launch details to the build output.
RUN DEBUG=pw:browser \
    /app/.playwright/node/linux-x64/node \
    /app/.playwright/package/cli.js \
    pdf about:blank /tmp/smoke.pdf \
    && test -s /tmp/smoke.pdf \
    && rm /tmp/smoke.pdf

ENTRYPOINT ["dotnet", "PTL.ExternalWeb.dll"]
