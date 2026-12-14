# forbes 프로그램 사용 가이드

`forbes`는 정적 파일 제공과 계약(Contracts) 파일 동기화를 지원하는 ASP.NET Core 호스트 프로그램입니다.

## 1) 실행 환경

- .NET SDK `10.0` 이상
- (선택) `curl` - API 테스트 시 사용
- `CodeMergeMethod=GitHub` 사용 시 GitHub Personal Access Token 필요

## 2) 빠른 시작

현재 폴더(`1.WebHost/forbes`)에서 실행합니다.

```powershell
dotnet restore .\forbes.csproj
dotnet build .\forbes.csproj
dotnet run --project .\forbes.csproj
```

- 기본 주소: `http://localhost:8420` (같은 PC에서만 접속)
- 기본 정적 파일 루트: `.\wwwroot`

레포 전체 설치/빌드가 필요한 경우(레포 루트 기준):

```powershell
.\install.ps1
.\build.ps1
```

## 3) Docker 배포

`1.WebHost/forbes/docker-compose.yml`은 `Contracts` 폴더를 호스트와 공유하도록 기본 설정되어 있습니다.

- 호스트 공유 경로: `1.WebHost/forbes/Contracts`
- 컨테이너 경로: `/app/Contracts`

레포 루트에서 이미지 빌드:

```powershell
docker build -f 1.WebHost/forbes/Dockerfile -t handstack-forbes:latest .
```

`1.WebHost/forbes` 폴더에서 compose 실행:

```powershell
docker compose up -d --build
```

접속 주소: `http://localhost:8420`

이미지는 `0.0.0.0:8420`에 바인딩하고 `AllowedHosts=*`를 지정합니다. compose의 `8420:8420`은 호스트의 모든 인터페이스에 포트를 열므로 다른 PC도 접속할 수 있습니다. dispatch API를 쓰려면 compose의 `environment`에 `Dispatch__ManagementKey`를 추가합니다.

## 4) 실행 옵션

- `--debug`: 디버거 연결 대기 모드 사용
- `--delay <seconds>`: 디버거 대기 시간(초), 기본값 `10`

예시:

```powershell
dotnet run --project .\forbes.csproj -- --debug --delay 20
```

## 5) 설정 파일

### `appsettings.json`

- `ContractsBasePath`: 계약 파일 기본 경로 (`$HANDSTACK_HOME/Contracts` 형식 지원)
- `WWWRootBasePath`: 정적 파일 루트 경로 (`$HANDSTACK_HOME/wwwroot` 형식 지원)
- `ContractViewPath`: 계약 뷰 정적 파일 제공 경로(선택). 비우면 `ContractsBasePath/wwwroot/HDS`를 기본값으로 사용하며, 존재할 경우 `/view` 요청 경로로 제공
- `AllowedOrigins`: 정적 파일 CORS 허용 오리진 목록(선택). 비우면 모든 오리진 차단
- `CodeMergeMethod`: `Manual` | `FileSync` | `GitHub`
- `Kestrel:Endpoints:Http:Url`: 서비스 바인딩 주소(기본 `http://localhost:8420`)
- `AllowedHosts`: 허용하는 `Host` 이름(기본 `localhost;127.0.0.1;[::1]`). 목록에 없는 이름의 요청은 400입니다.
- `Dispatch:ManagementKey`: dispatch API 관리 키(환경 변수 `Dispatch__ManagementKey`). 비어 있으면 dispatch API를 모두 거부합니다.

다른 PC에 제공하려면 `Kestrel:Endpoints:Http:Url`과 `AllowedHosts`(접속에 쓰는 도메인·IP)를 함께 바꿉니다. 리버스 프록시 뒤에서는 프록시가 보내는 `Host` 이름도 `AllowedHosts`에 있어야 합니다.

### `sync-secrets.json`

- `UserName`, `UserEmail`: GitHub 커밋 메시지 작성자 정보
- `FileSyncServer`, `FileSyncAccessToken`: FileSync 동기화용
- `GitHubPersonalAccessToken`: GitHub API 호출 토큰
- `GitHubRepositoryOwner`, `GitHubRepositoryName`, `GitHubRepositoryBranch`
- `GitHubRepositoryBasePath`: 원격 저장소 기준 경로(기본 `Contracts`)

예:

- 토큰은 파일에 직접 커밋하지 말고 환경 변수로 주입하는 방식을 권장합니다.

```json
{
    "UserEmail": "",
    "UserName": "",
    "FileSyncServer": "http://localhost:8421",
    "FileSyncAccessToken": "",
    "GitHubPersonalAccessToken": "...",
    "GitHubRepositoryOwner": "...",
    "GitHubRepositoryName": "forbes-project",
    "GitHubRepositoryBranch": "main",
    "GitHubRepositoryBasePath": "Contracts"
}

```

## 6) 동기화 모드

- `Manual`: 파일 동기화 비활성화
- `FileSync`: 로컬 변경 파일을 `FileSyncServer`로 전송합니다. 파일 삭제와 이름 변경(삭제 + 생성)도 서버에 전파하므로 forbes에서 지운 계약·정적 파일은 서버에서도 지워집니다.
- `GitHub`: 시작 시 원격/로컬 동기화 후 파일 변경을 GitHub에 반영
  - 시작 동기화는 모듈별로 원격 파일 목록을 하위 폴더까지 조회해 로컬 파일을 갱신하고, 원격에 없는 로컬 파일을 삭제합니다.
  - 목록 조회가 일부라도 실패하면(토큰·네트워크·권한 오류, 하위 폴더 오류) 그 모듈의 갱신·삭제·초기 업로드를 모두 건너뛰고 `tracelog`에 오류를 남깁니다. 다음 시작 때 다시 시도합니다.
  - 파일은 바이트 그대로 내려받고 올립니다. 이미지·폰트 같은 바이너리도 손상되지 않으며, 1MB를 넘어 응답의 내용이 비어 오는 파일은 raw 내용을 따로 받습니다. 내용을 받지 못하면 로컬 파일을 덮어쓰지 않고 건너뜁니다.
  - 원격 저장소에 모듈 폴더가 아직 없으면(404) 원격에 파일이 없는 정상 상태로 보고, 로컬 계약 파일을 GitHub에 초기 업로드합니다.
- 파일 감시는 이름·크기·마지막 쓰기 시각 변경을 모두 감지하고, 감시 오류(버퍼 초과, 디렉터리 일시 접근 불가 등)가 나면 감시기를 다시 만듭니다(1~10초 간격, 최대 60회). 오류가 난 동안의 변경은 놓칠 수 있으므로 오류 로그가 보이면 시작 동기화나 수동 확인이 필요합니다.
- `FileSync`/`GitHub` 변경 처리 중 예외(파일 잠금, 서버 연결 실패 등)는 해당 변경만 오류 로그로 남기고 모니터링은 계속합니다. 다른 프로그램이 쓰는 중인 파일도 공유 읽기로 열어 전송합니다.

모니터링 대상(Contracts 하위):

- `dbclient`: `*.xml`
- `function`: `featureMain*`, `featureMeta.json`, `featureSQL.xml`
- `transact`: `*.json`
- `wwwroot`: 모든 파일

## 7) API 사용법

기본 베이스 URL: `http://localhost:8420`

dispatch API(`/api/dispatch/*`)는 같은 PC를 포함한 모든 호출에 `X-Forbes-Key` 헤더가 필요합니다. 값이 `Dispatch:ManagementKey`와 다르거나 설정이 비어 있으면 401입니다. 키를 가진 호출자는 저장소의 어떤 `eventType`·`workflowId`든 실행할 수 있습니다.

### 7.1 repository_dispatch 트리거

```bash
curl -X POST "http://localhost:8420/api/dispatch/repository" \
  -H "X-Forbes-Key: <관리 키>" \
  -H "Content-Type: application/json" \
  -d "{\"eventType\":\"sync_config\",\"clientPayload\":{\"source\":\"external\",\"changedBy\":\"erp\"}}"
```

### 7.2 workflow_dispatch 트리거

```bash
curl -X POST "http://localhost:8420/api/dispatch/workflow" \
  -H "X-Forbes-Key: <관리 키>" \
  -H "Content-Type: application/json" \
  -d "{\"workflowId\":\".github/workflows/manual.yml\",\"ref\":\"main\",\"inputs\":{\"name\":\"erp\"}}"
```

`ref`는 생략하거나 `GitHubRepositoryBranch` 설정 값만 쓸 수 있고, 다른 값은 403입니다.

### 7.3 sync-secrets.json 조회/저장 (로컬 요청 전용)

루프백(로컬) 요청에서만 허용되며, 그 외 요청은 `403`을 반환합니다.

```bash
curl "http://localhost:8420/api/configuration/sync-secrets"

curl -X PUT "http://localhost:8420/api/configuration/sync-secrets" \
  -H "Content-Type: application/json" \
  -d "{\"config\":{\"userName\":\"...\",\"userEmail\":\"...\"}}"
```

## 8) 로그 위치

- 로그 폴더: `<EntryDirectoryPath>\tracelog`
- 로그 파일: `trace-YYYY-MM-DD.log`

`EntryDirectoryPath`를 설정하지 않으면 실행 파일 기준 경로를 사용합니다.

## 9) 문제 해결 체크리스트

- 8420 포트 충돌 시 `appsettings.json`의 Kestrel URL 변경
- 정적 파일 미노출 시 `WWWRootBasePath` 경로 확인
- GitHub 동기화/디스패치 실패 시 저장소 정보, 토큰, 브랜치명 확인 후 `tracelog` 점검
