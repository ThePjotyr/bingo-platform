# Build context is the repository root:
#   docker build -f deploy/pelican/Dockerfile -t ghcr.io/thepjotyr/bingo-pelican:latest .

FROM --platform=$BUILDPLATFORM node:24-alpine AS web-build
WORKDIR /src/frontend
COPY frontend/package.json frontend/package-lock.json* ./
RUN --mount=type=cache,target=/root/.npm \
    if [ -f package-lock.json ]; then npm ci; else npm install; fi
COPY frontend/ ./
RUN npx vite build

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS api-build
ARG TARGETARCH
WORKDIR /src/server
COPY server/global.json server/Directory.Build.props server/Directory.Packages.props server/Bingo.slnx ./
COPY server/src/Bingo.Api/Bingo.Api.csproj src/Bingo.Api/
RUN --mount=type=cache,id=nuget-${TARGETARCH},sharing=locked,target=/root/.nuget/packages \
    case "${TARGETARCH}" in \
      arm64) RID="linux-musl-arm64" ;; \
      amd64) RID="linux-musl-x64" ;; \
      *)     RID="linux-musl-${TARGETARCH}" ;; \
    esac \
    && dotnet restore src/Bingo.Api/Bingo.Api.csproj -r "${RID}"

COPY server/src/ src/

RUN --mount=type=cache,id=nuget-${TARGETARCH},sharing=locked,target=/root/.nuget/packages \
    case "${TARGETARCH}" in \
      arm64) RID="linux-musl-arm64" ;; \
      amd64) RID="linux-musl-x64" ;; \
      *)     RID="linux-musl-${TARGETARCH}" ;; \
    esac \
    && dotnet publish src/Bingo.Api/Bingo.Api.csproj \
      --configuration Release \
      --no-restore \
      -r "${RID}" \
      --self-contained false \
      -p:UseAppHost=false \
      --output /app/publish

FROM mcr.microsoft.com/dotnet/aspnet:10.0-alpine AS runtime

RUN apk add --no-cache bash curl jq tar tzdata icu-libs \
    && mkdir -p /opt/bingo/api /home/container/data /home/container/backups

COPY --from=api-build /app/publish /opt/bingo/api
COPY --from=web-build /src/frontend/dist /opt/bingo/api/wwwroot
COPY deploy/pelican/entrypoint.sh /entrypoint.sh

ARG BINGO_IMAGE_BUILD_ID=dev
RUN printf '%s\n' "${BINGO_IMAGE_BUILD_ID}" > /opt/bingo/IMAGE_BUILD_ID \
    && chmod 755 /entrypoint.sh \
    && chmod -R a+rX /opt/bingo \
    && chmod 777 /home/container

ENV HOME=/home/container \
    DOTNET_EnableDiagnostics=0 \
    DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=false \
    BINGO_DATA_DIR=/home/container/data

WORKDIR /home/container
ENTRYPOINT ["/entrypoint.sh"]
