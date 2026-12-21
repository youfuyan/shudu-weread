FROM ubuntu:22.04
RUN apt-get update && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
    ca-certificates libcurl4 libmd0 libstdc++6 util-linux locales iproute2 procps \
    && locale-gen en_US.UTF-8 && rm -rf /var/lib/apt/lists/*
WORKDIR /desk
