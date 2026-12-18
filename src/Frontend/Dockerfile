# Build context is the repository root, so the lockfile and nginx config stay with the app.
FROM node:22-alpine AS build
WORKDIR /src
COPY src/Frontend/package.json src/Frontend/package-lock.json ./
RUN npm ci
COPY src/Frontend/ ./
RUN npm run build

FROM nginx:1.27-alpine
COPY src/Frontend/nginx.conf /etc/nginx/conf.d/default.conf
COPY src/Frontend/security-headers.conf /etc/nginx/security-headers.conf
COPY --from=build /src/dist /usr/share/nginx/html
COPY src/Frontend/docker-entrypoint.d/40-write-config.sh /docker-entrypoint.d/40-write-config.sh
RUN sed -i 's/\r$//' /docker-entrypoint.d/40-write-config.sh \
    && chmod +x /docker-entrypoint.d/40-write-config.sh
