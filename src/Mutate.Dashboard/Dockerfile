# The mutate.net dashboard. Build from the repository root:
#   docker build -f src/Mutate.Dashboard/Dockerfile -t mutate-dashboard .
#   docker run -p 8080:8080 -v mutate-dashboard:/data -e Dashboard__ApiKeys=<key> mutate-dashboard
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /repo
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/Mutate.Core/ src/Mutate.Core/
COPY src/Mutate.Dashboard/ src/Mutate.Dashboard/
RUN dotnet publish src/Mutate.Dashboard/Mutate.Dashboard.csproj -c Release -o /app -p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app ./
# Reports live in one SQLite file on the /data volume.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    Dashboard__Database=/data/dashboard.db
RUN mkdir -p /data && chown "$APP_UID" /data
VOLUME /data
USER $APP_UID
EXPOSE 8080
HEALTHCHECK --interval=30s --timeout=5s CMD ["dotnet", "mutate-dashboard.dll", "--health-check"]
ENTRYPOINT ["dotnet", "mutate-dashboard.dll"]
