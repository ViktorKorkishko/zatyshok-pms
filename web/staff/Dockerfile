# syntax=docker/dockerfile:1
#
# Image zatyshok-web (report 2, 10.2): nginx serves the built staff workplace and passes /api, /swagger
# and /health to the API, so the browser talks to one origin and the API needs no CORS.
#   docker build -t zatyshok-web web/staff

FROM node:22-alpine AS build
WORKDIR /app
COPY package.json package-lock.json ./
RUN npm ci --no-audit --no-fund
COPY . .
RUN npm run build

FROM nginx:1.30-alpine AS web
# The templates become /etc/nginx/conf.d/*.conf at the start, with ${ZATYSHOK_API_URL} and the resolvers of the
# container (${NGINX_LOCAL_RESOLVERS}, from /etc/resolv.conf) put in.
COPY nginx/default.conf.template /etc/nginx/templates/
COPY nginx/security-headers.conf nginx/proxy.conf /etc/nginx/zatyshok/
COPY --from=build /app/dist /usr/share/nginx/html
# Where nginx passes the API requests: the api service of deploy/compose.yaml; on prod the private address of the API.
ENV ZATYSHOK_API_URL=http://api:8080 \
    NGINX_ENTRYPOINT_LOCAL_RESOLVERS=1
EXPOSE 80
HEALTHCHECK --interval=10s --timeout=3s --retries=3 CMD wget -q -O /dev/null http://127.0.0.1/nginx-health || exit 1
