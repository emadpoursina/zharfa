# Minimal sqlcmd 18 client for the Zharfa simulator and on-site captures.
#
# Microsoft publishes no standalone "mcr.microsoft.com/mssql-tools18" image:
# sqlcmd 18 ships inside the SQL Server 2022+ image under /opt/mssql-tools18
# (the 2019 image only has the old sqlcmd 17 under /opt/mssql-tools, and the
# archived mcr.microsoft.com/mssql-tools image is sqlcmd 13 on Ubuntu 16.04).
# This builds the same /opt/mssql-tools18 layout from Microsoft's official
# Ubuntu package feed, without the ~1.5 GB SQL Server engine.
#
#   docker build -t zharfa-mssql-tools18 deploy/mssql-tools
#   docker run --rm zharfa-mssql-tools18 -?            # sqlcmd 18 help
#
# The x86-64 packages are the only ones Microsoft ships, so the image is
# amd64-only (Apple Silicon needs Rosetta, like deploy/mabna-sim/).
#
# Dev tooling only: it is never part of the Zharfa runtime stack and never
# talks to live Mabna except during the documented read-only capture.

FROM ubuntu:22.04

ARG DEBIAN_FRONTEND=noninteractive
# msodbcsql18 (a dependency of mssql-tools18) requires the EULA at install time.
ENV ACCEPT_EULA=Y
ENV PATH="/opt/mssql-tools18/bin:${PATH}"

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        apt-transport-https \
        ca-certificates \
        curl \
        gnupg \
    && curl -fsSL https://packages.microsoft.com/keys/microsoft.asc \
        | gpg --dearmor -o /usr/share/keyrings/microsoft-prod.gpg \
    && echo "deb [arch=amd64,arm64,armhf signed-by=/usr/share/keyrings/microsoft-prod.gpg] https://packages.microsoft.com/ubuntu/22.04/prod jammy main" \
        > /etc/apt/sources.list.d/mssql-release.list \
    && apt-get update \
    && apt-get install -y --no-install-recommends \
        mssql-tools18 \
        unixodbc \
    && apt-get clean \
    && rm -rf /var/lib/apt/lists/*

ENTRYPOINT ["sqlcmd"]
