# syntax=docker/dockerfile:1
FROM node:22.14.0-bookworm-slim AS web
WORKDIR /web
COPY src/ProcureFlow.Web/package.json src/ProcureFlow.Web/package-lock.json ./
RUN --mount=type=cache,target=/root/.npm npm ci
COPY src/ProcureFlow.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS api
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/ProcureFlow.Domain/ProcureFlow.Domain.csproj src/ProcureFlow.Domain/
COPY src/ProcureFlow.Application/ProcureFlow.Application.csproj src/ProcureFlow.Application/
COPY src/ProcureFlow.Infrastructure/ProcureFlow.Infrastructure.csproj src/ProcureFlow.Infrastructure/
COPY src/ProcureFlow.Api/ProcureFlow.Api.csproj src/ProcureFlow.Api/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet restore src/ProcureFlow.Api
COPY src/ProcureFlow.Domain/ src/ProcureFlow.Domain/
COPY src/ProcureFlow.Application/ src/ProcureFlow.Application/
COPY src/ProcureFlow.Infrastructure/ src/ProcureFlow.Infrastructure/
COPY src/ProcureFlow.Api/ src/ProcureFlow.Api/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish src/ProcureFlow.Api -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble AS runtime
WORKDIR /app
# Attachments live outside the web root, on a volume the app user owns.
RUN mkdir /data && chown $APP_UID:$APP_UID /data
COPY --from=api /publish ./
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_HTTP_PORTS=8080 DataPath=/data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "ProcureFlow.Api.dll"]
