# The mutate.net dashboard. Build from the repository root:
#   docker build -f src/Mutate.Dashboard/Dockerfile -t mutate-dashboard .
#   docker run -p 8080:8080 -v mutate-dashboard:/data -e Dashboard__ApiKeys=<key> mutate-dashboard
# The app is portable IL, so it is compiled once on the build machine's own platform, and only the base image differs
# between linux/amd64 and linux/arm64: a multi-platform build needs no emulation.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Mutate.Core/ src/Mutate.Core/
COPY src/Mutate.Dashboard.Client/ src/Mutate.Dashboard.Client/
COPY src/Mutate.Dashboard/ src/Mutate.Dashboard/
RUN dotnet publish src/Mutate.Dashboard/Mutate.Dashboard.csproj -c Release -o /app -p:UseAppHost=false \
    && find /app/runtimes -mindepth 1 -maxdepth 1 ! -name linux-x64 ! -name linux-arm64 -exec rm -r {} + \
    && mkdir /data

# git, for projects that are added by their address. The base image has no package manager, so Ubuntu's own tool for such
# images (https://documentation.ubuntu.com/chisel/) takes the files it needs, HTTPS support included, out of the packages.
FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:11.0 AS git
ARG BUILDARCH TARGETARCH CHISEL_VERSION=v1.4.1
RUN curl -fsSL "https://github.com/canonical/chisel/releases/download/$CHISEL_VERSION/chisel_${CHISEL_VERSION}_linux_$BUILDARCH.tar.gz" | tar -xz -C /usr/local/bin chisel \
    && mkdir /git \
    && chisel cut --release ubuntu-26.04 --arch "$TARGETARCH" --root /git git_http-support

# Chiseled: no shell and no package manager, and it runs as a non-root user ($APP_UID, 1654).
FROM mcr.microsoft.com/dotnet/aspnet:11.0-resolute-chiseled
LABEL org.opencontainers.image.title="mutate.net dashboard" \
      org.opencontainers.image.description="Self-hosted dashboard for mutate.net mutation testing reports: score history, report pages and badges" \
      org.opencontainers.image.source="https://github.com/rafsanulhasan/mutate.net" \
      org.opencontainers.image.documentation="https://github.com/rafsanulhasan/mutate.net/blob/main/docs/dashboard.md" \
      org.opencontainers.image.licenses="MIT"
COPY --from=git /git /
WORKDIR /app
COPY --from=build /app ./
# Reports live in one SQLite file on the /data volume.
COPY --from=build --chown=1654:1654 /data /data
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Dashboard__Database=/data/dashboard.db
VOLUME /data
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s --start-period=10s CMD ["dotnet", "mutate-dashboard.dll", "--health-check"]
ENTRYPOINT ["dotnet", "mutate-dashboard.dll"]
