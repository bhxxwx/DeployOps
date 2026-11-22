FROM ubuntu:24.04

ENV DEBIAN_FRONTEND=noninteractive

RUN apt-get update && apt-get install -y \
    openssh-server \
    python3 \
    tmux \
    curl \
    sudo \
    ca-certificates \
    && rm -rf /var/lib/apt/lists/*

RUN mkdir -p /var/run/sshd /var/www/demo \
    && echo 'root:rootpass' | chpasswd \
    && useradd -m -s /bin/bash deploy \
    && echo 'deploy:deploypass' | chpasswd \
    && usermod -aG sudo deploy \
    && sed -i 's/#PermitRootLogin prohibit-password/PermitRootLogin yes/' /etc/ssh/sshd_config \
    && sed -i 's/#PasswordAuthentication yes/PasswordAuthentication yes/' /etc/ssh/sshd_config

EXPOSE 22 5000

CMD ["/usr/sbin/sshd", "-D"]
