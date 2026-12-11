FROM mcr.microsoft.com/dotnet/aspnet:10.0

# CLI 도구 설치
RUN apt-get update && \
    apt-get install -y curl wget net-tools iputils-ping vim unzip gnupg sudo bash bash-completion locales dmidecode lsof

RUN echo "source /etc/profile.d/bash_completion.sh" >> ~/.bashrc

# 한글 로케일 생성 및 적용
RUN echo "ko_KR.UTF-8 UTF-8" >> /etc/locale.gen && \
    locale-gen

# 환경 변수 설정
ENV LANG=ko_KR.UTF-8
ENV LANGUAGE=ko_KR:ko
ENV LC_ALL=ko_KR.UTF-8
ENV HANDSTACK_HOME=/opt/handstack
ENV DOTNET_RUNNING_IN_CONTAINER=true
ENV ASPNETCORE_URLS=http://0.0.0.0:8421
ENV PATH="/opt/handstack/tools/handstack:${PATH}"

# .NET SDK 10 설치
# RUN wget https://packages.microsoft.com/config/ubuntu/22.04/packages-microsoft-prod.deb -O packages-microsoft-prod.deb && \
#     dpkg -i packages-microsoft-prod.deb && \
#     rm packages-microsoft-prod.deb && \
#     apt-get update && \
#     apt-get install -y dotnet-sdk-10.0

# Node.js LTS 설치
RUN mkdir -p /etc/apt/keyrings && \
    curl -fsSL https://deb.nodesource.com/gpgkey/nodesource-repo.gpg.key | gpg --dearmor -o /etc/apt/keyrings/nodesource.gpg && \
    echo "deb [signed-by=/etc/apt/keyrings/nodesource.gpg] https://deb.nodesource.com/node_20.x nodistro main" | tee /etc/apt/sources.list.d/nodesource.list && \
    apt-get update && \
    apt-get install -y nodejs

RUN apt-get clean && \
    rm -rf /var/lib/apt/lists/*

# npm 글로벌 도구 설치: pm2 및 gulp-cli
RUN npm install -g pm2 gulp-cli

# Anaconda 설치
# RUN wget https://repo.anaconda.com/archive/Anaconda3-2023.03-Linux-x86_64.sh -O /tmp/anaconda.sh && \
#     bash /tmp/anaconda.sh -b -p /opt/anaconda && \
#     rm /tmp/anaconda.sh && \
#     /opt/anaconda/bin/conda init bash && \
#     /opt/anaconda/bin/conda install -y python=3.11
# 
# # Anaconda 가상 환경 생성 및 패키지 설치
# RUN /opt/anaconda/bin/conda create -n myenv python=3.11 -y && \
# 	/opt/anaconda/bin/conda run -n myenv pip install numpy pandas requests httpx PyMySQL pymssql asyncpg oracledb mapper-parser localStoragePy psutil logging4 suid xmltodict && \
# 	/opt/anaconda/bin/conda clean -ya

# Handstack 압축 파일 다운로드 및 배치
# COPY ./linux-x64.zip handstack.zip
ARG HANDSTACK_VERSION=v2026.12.2
RUN curl -fsSL -o handstack.zip "https://github.com/handstack77/handstack/releases/download/${HANDSTACK_VERSION}/linux-x64.zip"
RUN unzip handstack.zip -d /opt && \
     rm handstack.zip

# 모듈 및 구성 설치
# COPY ./handstack /opt/handstack

# Handstack 설치
RUN tr -d '\r' < /opt/handstack/install.sh > /opt/handstack/install_fixed.sh && mv /opt/handstack/install_fixed.sh /opt/handstack/install.sh && \
    chmod +x /opt/handstack/install.sh && \
    chmod +x /opt/handstack/app/ack && \
    chmod +x /opt/handstack/tools/handstack/handstack && \
    cd /opt/handstack && /opt/handstack/install.sh

# 서비스 및 디버깅 포트 노출
EXPOSE 8421
EXPOSE 9229

# 작업 디렉토리 설정
WORKDIR /opt/handstack/app

# 프로그램 시작
ENTRYPOINT ["/opt/handstack/app/ack"]

# 컨테이너를 계속 실행 상태로 유지
# CMD ["tail", "-f", "/dev/null"]

# Docker 빌드 및 실행 명령
# docker build -t myapp:1.0.0 -f Dockerfile .
# docker build --build-arg HANDSTACK_VERSION=v2026.12.2 -t myapp:1.0.0 -f Dockerfile .
# docker run -d --name myapp-1.0.0 -p 8421:8421 -v %cd%\contracts:/opt/handstack/contracts -v %cd%\log:/opt/handstack/log -v %cd%\modules:/opt/handstack/modules -v %cd%\sqlite:/opt/handstack/sqlite -v %cd%\storage:/opt/handstack/storage myapp:1.0.0
# docker run -d --name myapp-1.0.0 -p 8421:8421 myapp:1.0.0
# docker exec -it myapp-1.0.0 /bin/bash
# docker cp myapp-1.0.0:/opt/handstack/modules .
# docker cp ./modules myapp-1.0.0:/opt/handstack/modules
# docker stop myapp-1.0.0
# docker rm myapp-1.0.0
# docker rmi myapp:1.0.0
# docker commit myapp-1.0.0 myapp-commit
# docker save -o myimage.tar myapp-commit
# docker load -i myimage.tar