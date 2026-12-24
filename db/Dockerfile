# MariaDB with current Ubuntu packages and a rebuilt gosu. The official image ships a gosu that was
# built with an old Go version, which security scanners report.
FROM --platform=$BUILDPLATFORM golang:1.27.5@sha256:69a66737734b5ce5a8fd0d5f4a6f2cfa052d4c5771d9617947b0603680551deb AS gosu
ARG TARGETARCH
RUN git clone --depth 1 --branch 1.20 https://github.com/tianon/gosu.git /src
WORKDIR /src
RUN CGO_ENABLED=0 GOOS=linux GOARCH=$TARGETARCH go build -trimpath -o /usr/local/bin/gosu .

FROM mariadb:11.8@sha256:2b25eed044d8a905fc485627cd479a424b44561ae5f5a39b63cc3e89edbb20d8
# Upgrades only packages with a fix, and keeps the MariaDB version of the image.
RUN apt-mark hold 'mariadb-*' && apt-get update && DEBIAN_FRONTEND=noninteractive apt-get upgrade -y \
    && apt-mark unhold 'mariadb-*' && rm -rf /var/lib/apt/lists/*
COPY --from=gosu /usr/local/bin/gosu /usr/local/bin/gosu
