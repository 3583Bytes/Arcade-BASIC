# Container image for an Arcade BASIC terminal server.
#
# Build from the repository root:
#   docker build -f docs/deploy/Dockerfile -t arcade-app .
#
# Run only on a private network behind a TLS proxy; never publish 8080.

FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
RUN apt-get update \
    && apt-get install -y --no-install-recommends clang zlib1g-dev \
    && rm -rf /var/lib/apt/lists/*
WORKDIR /src
COPY Directory.Build.props Directory.Packages.props global.json Polyfill.cs ./
COPY src/ src/
COPY desktop/player/app-Info.plist desktop/player/
COPY desktop/player/icons/ desktop/player/icons/
RUN dotnet publish src/ArcadeBasic.Cli/ArcadeBasic.Cli.csproj \
    -c Release -r linux-x64 -o /out

FROM mcr.microsoft.com/dotnet/runtime-deps:10.0
WORKDIR /app
COPY --from=build /out/arcade-basic /app/arcade-basic
COPY docs/deploy/app.bas /app/app.bas
USER 10001
EXPOSE 8080
ENTRYPOINT ["/app/arcade-basic", "serve", "/app/app.bas", "--allow-remote", "--behind-proxy"]
