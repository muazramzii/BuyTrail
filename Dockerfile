# syntax=docker/dockerfile:1
FROM node:22.14.0-bookworm-slim AS web
WORKDIR /web
COPY src/BuyTrail.Web/package.json src/BuyTrail.Web/package-lock.json ./
RUN --mount=type=cache,target=/root/.npm npm ci
COPY src/BuyTrail.Web/ ./
RUN npm run build

FROM mcr.microsoft.com/dotnet/sdk:10.0.405-noble AS api
WORKDIR /source
COPY global.json Directory.Build.props Directory.Packages.props ./
COPY src/BuyTrail.Domain/BuyTrail.Domain.csproj src/BuyTrail.Domain/
COPY src/BuyTrail.Application/BuyTrail.Application.csproj src/BuyTrail.Application/
COPY src/BuyTrail.Infrastructure/BuyTrail.Infrastructure.csproj src/BuyTrail.Infrastructure/
COPY src/BuyTrail.Api/BuyTrail.Api.csproj src/BuyTrail.Api/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet restore src/BuyTrail.Api
COPY src/BuyTrail.Domain/ src/BuyTrail.Domain/
COPY src/BuyTrail.Application/ src/BuyTrail.Application/
COPY src/BuyTrail.Infrastructure/ src/BuyTrail.Infrastructure/
COPY src/BuyTrail.Api/ src/BuyTrail.Api/
RUN --mount=type=cache,target=/root/.nuget/packages dotnet publish src/BuyTrail.Api -c Release --no-restore -o /publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0.16-noble AS runtime
WORKDIR /app
# Attachments live outside the web root, on a volume the app user owns.
RUN mkdir /data && chown $APP_UID:$APP_UID /data
COPY --from=api /publish ./
COPY --from=web /web/dist ./wwwroot
ENV ASPNETCORE_HTTP_PORTS=8080 DataPath=/data
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["dotnet", "BuyTrail.Api.dll"]
