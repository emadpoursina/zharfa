# Zharfa web image — builds the shared Persian RTL frontend, serves it behind
# nginx, which is also the Demo 1 reverse proxy for /api.
# Build context is the repo root:  docker build -f deploy/web/Dockerfile .
# The Node stage runs on the build machine's platform (its output is static files).
FROM --platform=$BUILDPLATFORM node:24-alpine AS build
WORKDIR /app
COPY frontend/package.json frontend/package-lock.json* ./
RUN npm install --no-audit --no-fund
COPY frontend/ .
RUN npm run build

FROM nginx:1.30-alpine AS runtime
ARG ZHARFA_VERSION=0.0.0-dev
LABEL org.opencontainers.image.title="zharfa-web" \
      org.opencontainers.image.version="$ZHARFA_VERSION"
COPY deploy/web/nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
