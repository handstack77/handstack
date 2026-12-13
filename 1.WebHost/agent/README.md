# handstack-agent

`handstack-agent`는 호스트 서버에서 여러 `ack` 프로세스를 제어하기 위한 관리 API 서버입니다.

## 공개 API

아래 항목은 현재 코드에서 외부에 노출되는 모든 Controller API입니다.

### 기본 상태 / 사용자 인증

| Method | Path | 인증 | 설명 |
| --- | --- | --- | --- |
| `GET` | `/` | 없음 | 에이전트 상태 확인용 헬스 체크입니다. `name`, `now`, `status`를 반환합니다. |
| `GET` | `/validate/{key}` | 없음 | 전달한 관리 키 문자열을 검증합니다. `valid`, `header`를 반환합니다. |
| `POST` | `/auth/login` | 없음 | `Users` 섹션의 `EmailID`, `Password`로 로그인합니다. 성공 시 `handstack-agent-auth` 쿠키를 발급합니다. |
| `GET` | `/auth/me` | 인증 쿠키 | 현재 로그인 사용자 정보와 역할을 반환합니다. |
| `POST` | `/auth/logout` | 인증 쿠키 | 로그인 쿠키를 제거합니다. |

### 관리 API (`Agent:ManagementHeaderName`, 기본 `X-Management-Key`)

| Method | Path | 설명 |
| --- | --- | --- |
| `GET` | `/targets` | 관리 대상 프로세스 목록을 반환합니다. |
| `GET` | `/targets/{targetAckId}/status` | 대상 프로세스의 현재 상태를 반환합니다. |
| `GET` | `/targets/{targetAckId}/manifest` | 대상의 `PackageMakeCommand`를 실행해 생성된 `deploy-filelist.txt`를 다운로드합니다. |
| `POST` | `/targets/{targetAckId}/start` | 대상 프로세스를 시작합니다. |
| `POST` | `/targets/{targetAckId}/stop` | 대상 프로세스를 중지합니다. ack의 `/stop`을 먼저 호출해 정상 종료를 기다린 뒤, `StopTimeoutSeconds` 안에 끝나지 않을 때만 강제 종료합니다. |
| `POST` | `/targets/{targetAckId}/restart` | 대상 프로세스를 재시작합니다. |
| `GET` | `/settings/{targetAckId}/diagnostics` | 대상 `ack` 런타임 진단 정보를 조회합니다. 프로세스가 실행 중이어야 합니다. |
| `GET` | `/settings/{targetAckId}` | 대상의 `appsettings.json` 전체 내용을 조회합니다. |
| `POST` | `/settings/{targetAckId}` | 요청 본문의 `AppSettings` 객체를 포함한 JSON을 저장합니다. 본문의 최상위 섹션(`AppSettings`, `Serilog` 등)만 교체하고 본문에 없는 섹션은 파일의 기존 값을 유지하며, 임시 파일에 쓴 뒤 교체합니다. |
| `GET` | `/modules/{targetAckId}/{moduleId}` | 대상의 `module.json` 전체 내용을 조회합니다. |
| `POST` | `/modules/{targetAckId}/{moduleId}` | 요청 본문의 `module.json` JSON을 저장합니다. |
| `GET` | `/stats` | 호스트의 CPU, 메모리, 디스크, 네트워크 통계를 반환합니다. |
| `GET` | `/logs/{targetAckId}?file={file}&rows={rows}` | 지정한 실행 중 `ack` 대상의 로그 파일 마지막 행을 반환합니다. |
| `GET` | `/logtree/{targetAckId}` | 지정한 실행 중 `ack` 대상의 로그 디렉터리 트리를 반환합니다. |

### 호스트 브리지 API (`Agent:HostBridge:HeaderName`, 기본 `X-Bridge-Key`)

| Method | Path | 설명 |
| --- | --- | --- |
| `GET` | `/bridge/targets/{targetAckId}/status` | 브리지 모드에서 대상 프로세스 상태를 반환합니다. |
| `POST` | `/bridge/targets/{targetAckId}/start` | 브리지 모드에서 대상 프로세스를 시작합니다. |
| `POST` | `/bridge/targets/{targetAckId}/stop` | 브리지 모드에서 대상 프로세스를 중지합니다. |
| `POST` | `/bridge/targets/{targetAckId}/restart` | 브리지 모드에서 대상 프로세스를 재시작합니다. |

`/logs/{targetAckId}`는 지정한 실행 중 `ack` 대상의 `WorkingDirectory/../log`에서 로그를 읽어옵니다. `file`을 생략하면 최신 `app*.log`를 우선 선택하고, `rows`를 생략하면 `300`행, 최대 `5000`행을 반환합니다. `file`은 로그 디렉터리 하위의 상대경로만 허용합니다.
`/logtree/{targetAckId}`는 지정한 실행 중 `ack` 대상의 `WorkingDirectory/../log` 디렉터리 하위 파일/폴더를 트리(JSON)로 반환합니다.
`/settings/{targetAckId}` 저장은 `appsettings.json` 저장 후 `/globalconfiguration/apply` 런타임 적용을 시도하며, 응답의 `restartRequiredKeys`로 재시작 필요 항목을 확인할 수 있습니다.
`/modules/{targetAckId}/{moduleId}` 저장은 `module.json` 저장 후 `ModuleConfig:EventAction`, `ModuleConfig:SubscribeAction`이 포함된 경우 `/moduleconfiguration/mediatr/{moduleId}/apply` 런타임 적용을 시도하며, 응답의 `restartRequiredPaths`로 재시작 필요 항목을 확인할 수 있습니다.
`/bridge/targets/*` API는 `Agent:HostBridge:Enabled=true`일 때만 활성화되며, 비활성 상태에서는 `404 Not Found`를 반환합니다.

`agent`는 `Agent:StateDirectoryPath`의 `{targetAckId}.json`에 대상의 마지막 PID와 시작 시각을 저장하고, 재시작 뒤 그 PID를 대상으로 다시 붙을 수 있습니다. 저장된 PID의 프로세스는 시작 시각(허용 오차 2초)과 대상의 `ExecutablePath`가 모두 일치할 때만 대상으로 인정합니다. `ExecutablePath`가 경로가 아니라 이름이면 프로세스 이름으로 비교합니다. 시작 시각이 저장돼 있지 않거나 프로세스의 시작 시각이나 실행 파일 경로를 읽을 수 없으면 인정하지 않고, 경고 로그(`저장된 PID의 프로세스를 대상으로 인정하지 않습니다`)를 남긴 뒤 상태 파일의 PID와 시작 시각을 비웁니다. 이 경우 `ExecutablePath`와 프로세스 이름으로 실행 중인 프로세스를 다시 찾습니다. 재부팅 등으로 PID가 다른 프로세스에 재사용돼도 `stop`·`restart`가 그 프로세스를 종료하지 않습니다.

## 설정

`appsettings.json`의 `Agent` 섹션에서 관리 키, 브리지, 타깃 프로세스 설정을 구성하고 `Users` 섹션에서 로그인 계정을 구성합니다.

- `ManagementHeaderName`: 기본 `X-Management-Key`
- `ManagementKey`: 중앙 서버에서 호출할 인증 키. 16자 이상의 임의 값을 반드시 설정합니다(환경 변수 `Agent__ManagementKey`). 비어 있거나 짧거나 `CHANGE-THIS`가 들어 있으면 기동에 실패합니다.
- `Targets`: 제어 대상 `ack` 프로세스 목록
- `Targets[*].PackageMakeCommand`: `/targets/{targetAckId}/manifest`에서 실행할 publish-package make 명령. 다운로드 파일 이름은 `{targetAckId}-manifest-yyyyMMddHHmmss.txt`입니다.
- `Targets[*].HostAccessID`, `Targets[*].StopTimeoutSeconds`: stop/restart의 정상 종료 요청과 대기 시간. ack 주소는 `Arguments`의 `--port` → `StatusProbeUrl` 포트 → 8421 순서로 정하며 `http://127.0.0.1:{port}/stop?hostAccessID=`를 호출합니다. `HostAccessID`가 비어 있거나 기본값(`HANDSTACK_HOSTACCESSID`, 그 SHA-256 해시)이면 ack와 같은 규칙으로 이 호스트의 머신 ID에서 해시를 유도해 보냅니다(ack도 기본값이어야 일치). ack에 설치별 `HostAccessID`를 설정했다면 그 값의 SHA-256 해시를 여기에 적으세요. 키가 맞지 않아 정상 종료 요청이 거부되면 기존처럼 강제 종료합니다.
- `HostBridge`: `/bridge/targets/*` API 활성화 여부, 브리지 헤더명, 브리지 키 설정. `Enabled=true`이면 `BridgeKey`에도 `ManagementKey`와 같은 규칙을 적용합니다.
- `AuditLog`: `/targets` API 요청 감사 로그(`logger/api/log/insert`) 설정

`Users` 섹션은 `/auth/login`에 사용하는 계정 목록이며 `EmailID`, `PasswordHash`, `Password`, `UserName`, `Roles`, `CreatedAt`, `ExpiredAt` 값을 포함할 수 있습니다. 기본 계정은 없으므로 화면에 로그인하려면 계정을 추가합니다.

```powershell
dotnet agent.dll --hash-password
```

비밀번호를 입력하면 `PasswordHash`에 넣을 값(PBKDF2-SHA256)을 출력합니다. `PasswordHash`가 있으면 `Password`는 무시합니다. 평문 `Password`도 받지만 시작할 때 경고합니다.

기본 바인딩은 `http://0.0.0.0:8422`이고 평문 HTTP입니다. 외부에 노출할 때는 방화벽으로 접근 대상을 제한하고 TLS를 종단하는 프록시 뒤에 두세요.

`AuditLog:Enabled=true`일 때 `/targets` API 호출은 `누가(사용자/클라이언트IP)`, `언제`, `무엇(액션/타깃/결과)` 정보를 `logger` 모듈로 전송합니다.

`/settings`, `/modules` API는 파일 저장 후 ACK 런타임 적용 API를 호출합니다.

- `/settings/{targetAckId}`: `appsettings.json` 저장(최상위 섹션 단위 병합, 임시 파일 교체) + `/globalconfiguration/apply` 호출
- `/modules/{targetAckId}/{module-id}`: `module.json` 저장 + MediatR(`EventAction`, `SubscribeAction`)는 `/moduleconfiguration/mediatr/{module-id}/apply` 호출
- 응답의 `restartRequiredKeys`/`restartRequiredPaths`로 재시작 필요 항목을 확인할 수 있습니다.

## 로컬 실행

```powershell
$env:Agent__ManagementKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
dotnet run --project 1.WebHost/agent/agent.csproj
```

예시 호출(같은 키를 사용):

```powershell
$headers = @{ "X-Management-Key" = $env:Agent__ManagementKey }
Invoke-RestMethod -Uri "http://localhost:8422/targets" -Headers $headers
```

## 호스트 브리지 모드 (Docker -> Host 프로세스 제어)

Docker 컨테이너 내부 `agent`가 호스트의 `ack.exe`를 제어해야 할 경우, **호스트에 브리지 agent**를 하나 더 실행하고 컨테이너 agent가 이를 호출하도록 구성합니다.

### 1) 호스트 브리지 실행

```powershell
$env:ASPNETCORE_URLS='http://0.0.0.0:8584'
$env:Agent__HostBridge__Enabled='true'
$env:Agent__HostBridge__HeaderName='X-Bridge-Key'
$env:Agent__HostBridge__BridgeKey=[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$env:Agent__ManagementKey=[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
$env:Agent__Targets__0__UseCommandBridge='false'
$env:Agent__Targets__0__ExecutablePath='C:\handstack\app\ack.exe'
$env:Agent__Targets__0__WorkingDirectory='C:\handstack\app'
dotnet run --project 1.WebHost/agent/agent.csproj --no-launch-profile
```

### 2) Docker agent 실행(브리지 위임)

```powershell
docker run -d --name handstack-agent-local -p 8422:8422 -e Agent__Targets__0__UseCommandBridge=true -e Agent__Targets__0__CommandBridgeUrl=http://host.docker.internal:8584 -e Agent__Targets__0__CommandBridgeHeaderName=X-Bridge-Key -e Agent__Targets__0__CommandBridgeKey=$env:Agent__HostBridge__BridgeKey -e Agent__ManagementKey=$env:Agent__ManagementKey handstack-agent:latest
```

이 구성이 적용되면 컨테이너 `agent`의 `/targets/{targetAckId}/start|stop|restart|status` 요청은 호스트 브리지의 `/bridge/targets/{targetAckId}/...`로 전달됩니다.

## Windows Service 등록 예시

등록 전에 게시 폴더의 `appsettings.json`에 `Agent:ManagementKey`를 설정하거나 시스템 환경 변수 `Agent__ManagementKey`를 지정합니다. 없으면 서비스가 시작하지 않습니다.

```powershell
dotnet publish 1.WebHost/agent/agent.csproj -c Release -o C:\handstack\agent
sc.exe create handstack-agent binPath= "C:\handstack\agent\agent.exe --urls http://0.0.0.0:8422" start= auto
sc.exe start handstack-agent
```

## Ubuntu systemd 등록 예시

```bash
dotnet publish 1.WebHost/agent/agent.csproj -c Release -o /opt/handstack/agent
```

`/etc/systemd/system/handstack-agent.service`:

```ini
[Unit]
Description=HandStack Agent
After=network.target

[Service]
WorkingDirectory=/opt/handstack/agent
ExecStart=/opt/handstack/agent/agent --urls http://0.0.0.0:8422
Restart=always
RestartSec=5
User=www-data
Environment=ASPNETCORE_ENVIRONMENT=Production
EnvironmentFile=/etc/handstack/agent.env

[Install]
WantedBy=multi-user.target
```

`/etc/handstack/agent.env`는 root만 읽을 수 있게 만들고(`chmod 600`) 키를 넣습니다.

```ini
Agent__ManagementKey=<openssl rand -base64 32의 출력>
```

적용:

```bash
sudo systemctl daemon-reload
sudo systemctl enable handstack-agent
sudo systemctl start handstack-agent
```
