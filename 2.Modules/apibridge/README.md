# apibridge 모듈

`apibridge`는 .NET 파일 기반 앱(`api.cs` 한 파일로 만든 ASP.NET Core API 서버)을 HandStack 안에서 중앙 관제하는 업무 모듈입니다.

- **관제**: 서버 정의 파일로 등록한 API 서버를 시작·중지·재시작하고, 트래픽 빼기(drain)·복구(resume), 상태·로그 조회를 제공합니다.
- **중개**: transact 거래(CommandType `A`, `.abr` 계약)와 직접 중개 경로(`/apibridge/api/relay/{serverID}/{path}`)로 요청과 응답을 전달합니다.
- **감시**: 주기적으로 `/health/ready`, `/admin/status`를 확인하고 `AutoStart`, `RestartPolicy`에 따라 서버를 자동 시작·재시작합니다.

apibridge에 맞춘 서버 템플릿은 `Templates/todo-api`에 있습니다. 새 서버를 만들 때는 이 템플릿의 규약(아래 "서버 규약")을 따릅니다.

## 요청 흐름

```text
화면(syn.js) ─▶ /transact/api/transaction/execute (.txn CommandType A)
   └─ RoutingCommandUri "HDS|*|A|{환경}" ─▶ POST /apibridge/api/execution
        └─ .abr 계약
             ├─ <request>    ─▶ 파일 기반 앱 /api/... ─▶ <output path> 매핑 ─▶ 거래 응답
             └─ <management> ─▶ list/status/logs/start/stop/restart/drain/resume
외부 호출 ─▶ /apibridge/api/relay/{serverID}/{path} ─▶ 파일 기반 앱 (스트리밍 전달)
관제 화면(ABR010)·운영 도구 ─▶ /apibridge/api/server/... (관리 REST 직접 호출)
```

## 디렉터리

| 경로 | 설명 |
| --- | --- |
| `module.json` | 모듈 설정 |
| `Contracts/apibridge/servers/{ServerID}.json` | 서버 정의 파일 |
| `Contracts/apibridge/{ApplicationID}/{ProjectID}/{TransactionID}.abr` | 중개·관리 계약 |
| `Contracts/transact/...` | apibridge 예제 거래 계약(CommandType `A`) |
| `Templates/todo-api` | apibridge 최적화 파일 기반 앱 템플릿 |
| `wwwroot/apibridge/view/ABR/ABR010.html` | 서버 관제 화면(`/apibridge/view/ABR/ABR010.html`). 관리 REST(`/apibridge/api/server/*`)를 직접 호출합니다. |
| `apibridge.http` | 관리 REST·중개 호출 예제 |

## 서버 정의 파일

`ServerDefinitionPath`(기본 `../contracts/apibridge/servers`)의 `{ServerID}.json`을 읽습니다. 파일을 추가·수정·삭제하면 파일 감시로 바로 반영되며, 이미 실행 중인 서버에는 다음 시작부터 적용됩니다.

```json
{
    "ServerID": "todo-api",
    "Name": "할 일 API 예제",
    "Use": true,
    "ManagementMode": "Process",
    "LaunchType": "Source",
    "WorkingDirectory": "../modules/apibridge/Templates/todo-api",
    "SourceFile": "api.cs",
    "BindAddress": "127.0.0.1",
    "Port": 5180,
    "Environment": { "ASPNETCORE_ENVIRONMENT": "Production" },
    "AdminToken": "change-this-admin-token",
    "AutoStart": false,
    "RestartPolicy": "OnFailure",
    "RelayPathPrefixes": [ "/api/" ]
}
```

| 키 | 기본값 | 설명 |
| --- | --- | --- |
| `ServerID` | (필수) | 영문·숫자·`_`·`-` 1~64자. 파일 이름과 같아야 합니다. |
| `Use` | `true` | `false`면 시작·중개를 거부합니다. |
| `ManagementMode` | `Process` | `Process`: apibridge가 프로세스를 실행·감시합니다. `External`: 이미 실행 중인 서버를 health·admin API로만 관제합니다(시작 불가). |
| `LaunchType` | `Source` | `Source`: `dotnet build {SourceFile} -c Release` 후 결과 DLL을 실행합니다. `Executable`: `ExecutablePath`(게시본)를 실행합니다. `.dll`이면 `dotnet`으로 실행합니다. |
| `WorkingDirectory` | (Process 필수) | 상대 경로는 `ServerBasePath` 기준입니다. |
| `SourceFile`, `ExecutablePath`, `Arguments` | `api.cs`, `""`, `""` | 실행 대상과 추가 인수 |
| `BindAddress`, `Port` | `127.0.0.1`, (Process 필수) | `ASPNETCORE_URLS`로 주입합니다. |
| `BaseUrl` | Process는 자동 계산 | External 모드에서는 필수입니다. 경로 없는 `http(s)` 주소만 허용합니다. |
| `Environment` | `{}` | 추가 환경 변수 |
| `AdminToken` | `""` | `Admin__Token`으로 주입하고 `X-Admin-Token` 헤더로 관리 API를 호출합니다. 응답·로그에는 노출하지 않습니다. |
| `AutoStart` | `false` | ack 시작 시 자동 시작 |
| `RestartPolicy`, `MaxRestartCount` | `OnFailure`, `5` | 비정상 종료 시 2·4·8…최대 60초 간격으로 다시 시작하고, 10분 안에 한도를 넘으면 멈춥니다. |
| `StartTimeoutSeconds`, `StopTimeoutSeconds` | `60`, `30` | 준비 대기, 정상 종료 대기 시간 |
| `RequestTimeoutSeconds` | 모듈 기본값 | 거래·중개 요청 제한 시간 |
| `RelayPathPrefixes` | `["/api/"]` | 직접 중개를 허용할 경로 접두사 |

`Process` 모드 서버에는 다음 환경 변수를 주입합니다: `ASPNETCORE_URLS`, `Admin__Token`, `ApiBridge__ServerID`, `ApiBridge__LogFile`(`{ServerLogBasePath}/{ServerID}/app.log`).

> 운영 주의: ack 기본 설정 `AppSettings:IsModulePurgeContract=true`는 ack 시작 시 `%HANDSTACK_HOME%/contracts`를 비우고 각 모듈의 `Contracts`를 다시 복사합니다. 운영 서버 정의는 모듈 원본 `Contracts/apibridge/servers`에 두어 배포하거나, `ServerDefinitionPath`를 contracts 밖(예: `../apiservers/servers`)으로 지정하세요.

## 프로세스 수명 주기

- 시작: `/health/ready`가 200이 될 때까지 `StartTimeoutSeconds`만큼 기다립니다. 그 사이 프로세스가 끝나면 `console.log` 마지막 부분을 오류로 돌려줍니다.
- 중지: `POST /admin/stop`(토큰) → (Linux·macOS) SIGTERM → `StopTimeoutSeconds` 대기 → 프로세스 트리 강제 종료 순서입니다. External 모드는 `/admin/stop`만 보냅니다.
- ack가 종료돼도 자식 서버는 계속 실행됩니다. 실행 정보는 `StateBasePath/{ServerID}.json`(PID, 프로세스 시작 시각)에 저장하고, ack가 다시 시작하면 같은 프로세스에 재부착합니다. 재부착한 프로세스의 콘솔 출력은 받을 수 없으므로 서버는 `ApiBridge:LogFile`에 직접 로그를 남겨야 합니다.
- Linux에서 ack를 systemd로 실행하면 기본 `KillMode=control-group`이 자식 서버도 함께 종료합니다. 서버를 유지하려면 ack 서비스에 `KillMode=process`를 설정하세요.
- `Source` 실행은 빌드 결과 디렉터리를 작업 디렉터리로 사용하므로 실행 중에도 원본 폴더(모듈 폴더 포함)를 다시 배포할 수 있습니다.
- `Source` 실행에는 .NET SDK가 필요합니다. ASP.NET Core 런타임만 있는 환경(예: ack Docker 이미지의 `aspnet:10.0` 단계)에서는 `dotnet publish api.cs -c Release -o <폴더>`로 게시한 결과를 `LaunchType: "Executable"`로 실행합니다.
- 상태 값: `Stopped`, `Starting`, `Running`, `Draining`, `Stopping`, `Failed`, `Unreachable`

## .abr 계약

```xml
<mapper xmlns="contract.xsd">
    <header>
        <application>HDS</application>
        <project>TST</project>
        <transaction>TST030</transaction>
        <server>todo-api</server>
        <use>Y</use>
        <timeout>30</timeout>
        <desc>todo-api 중개 예제</desc>
    </header>
    <commands>
        <request id="LA01" seq="0" use="Y" desc="목록">
            <method>GET</method>
            <path>/api/todos</path>
            <querystrings><value id="q">{@Keyword}</value></querystrings>
            <output type="Grid" path="" />
            <param id="@Keyword" type="String" length="100" value="NULL" />
        </request>
        <request id="IA01" seq="0" desc="등록">
            <method>POST</method>
            <path>/api/todos</path>
            <body type="json">{ "title": {#Title} }</body>
            <output type="Form" path="" />
            <param id="@Title" type="String" length="200" value="NULL" required="true" />
        </request>
        <management id="LA02" seq="0" action="list"><output type="Grid" /></management>
    </commands>
</mapper>
```

- `id`+`seq`가 거래의 `ServiceID`+입력 순번입니다(QueryID `App|Project|Transaction|{id}{seq:00}`).
- `<request>`: `method`(GET·POST·PUT·PATCH·DELETE·HEAD·OPTIONS), `path`(`/`로 시작, 서버 BaseUrl에만 결합), `querystrings/value`, `headers/header`, `body`(`type="json|raw|params"`, `contentType`), `output`, `param`.
  - `path`에 절대 URL, `..`, `/admin`, `/health`는 사용할 수 없습니다. 관리 동작은 `<management>`를 사용합니다.
  - 템플릿: `{@이름}`은 값 그대로(`path`에서는 URL 인코딩), `{#이름}`은 JSON 문자열(`"..."`, null은 `null`)로 바꿉니다. 값이 비어 있는 `{@이름}` 쿼리 문자열은 보내지 않습니다.
  - `body type="params"`는 `<param>` 목록을 형식에 맞춘 JSON 객체로 보냅니다.
  - `<output path="items.rows" type="Grid|Form" />`: 응답 JSON의 도트 경로를 결과로 바꿉니다. 배열은 여러 행, 객체는 한 행, 원시값은 `Value` 열이 되며 중첩 객체·배열은 JSON 문자열로 넣습니다. 출력 개수와 순서는 `.txn`의 Outputs와 같아야 합니다.
  - 2xx가 아니면 `"{상태코드} {사유}: {error|message|title|detail 또는 본문 앞 500자}"`를 거래 오류로 돌려줍니다.
- `<management action="list|status|logs|start|stop|restart|drain|resume" server="{@ServerID}">`: 서버 관리 동작을 실행합니다. `logs`는 `Source`(`console`|`app`), `Lines` 매개변수를 받습니다.
  - 거래로 실행할 수 있는 동작은 `module.json`의 `TransactionManagementActions`로 제한합니다.
  - `HDS/ABR/ABR010`(`.abr`·`.json`)은 관리 동작을 거래로 실행하는 참고 계약입니다. 관제 화면은 이 거래를 쓰지 않고 관리 REST를 직접 호출합니다.

## API

| 경로 | 설명 |
| --- | --- |
| `POST /apibridge/api/execution` | transact가 호출하는 거래 실행 진입점 |
| `GET /apibridge/api/execution/meta` | 로드된 계약 목록 |
| `GET /apibridge/api/server/list` | 서버 목록·상태 |
| `GET /apibridge/api/server/status?serverID=` | 서버 상태(즉시 확인) |
| `POST /apibridge/api/server/{start,stop,restart,drain,resume}?serverID=` | 관리 동작(실패 시 409) |
| `GET /apibridge/api/server/logs?serverID=&lines=&source=console\|app` | 서버 로그 |
| `POST /apibridge/api/server/reload` | 서버 정의·계약 다시 읽기 |
| `GET·POST·PUT·PATCH·DELETE /apibridge/api/relay/{serverID}/{path}` | 직접 중개 |

모든 API는 모듈 인증(같은 PC, `AuthorizationKey` 헤더, `AllowClientIP`)을 통과해야 하며, `server/*`는 `RequestOrigin` 필터도 적용합니다.

직접 중개는 `RelayPathPrefixes`에 맞는 경로만 전달합니다. `Host`, `Cookie`, `AuthorizationKey`, `X-Admin-Token`, `X-Api-Key`, 전달 헤더(`X-Forwarded-*`, `Forwarded`, `X-Real-IP`), hop-by-hop 헤더는 지우고 `X-HandStack-GlobalID`, `X-Forwarded-For`를 붙입니다. 응답의 `Set-Cookie`는 전달하지 않습니다. 서버가 중지·drain 상태이면 503을 돌려줍니다.

## module.json 설정

| 키 | 기본값 | 설명 |
| --- | --- | --- |
| `AuthorizationKey`, `AllowClientIP` | `""`, `[]` | 모듈 직접 호출 인증 |
| `ContractBasePath` | `["../contracts/apibridge"]` | `.abr` 계약 경로 |
| `IsContractFileWatching` | `true` | 계약·서버 정의 파일 감시 |
| `ServerDefinitionPath` | `../contracts/apibridge/servers` | 서버 정의 경로 |
| `ServerBasePath` | `../apiservers` | 서버 정의의 상대 `WorkingDirectory` 기준 |
| `StateBasePath` | `../tmp/apibridge/state` | 재부착용 프로세스 상태 파일 |
| `ServerLogBasePath` | `../log/apibridge/servers` | `{ServerID}/console.log`, `{ServerID}/app.log` |
| `DotNetExecutablePath` | `dotnet` | Source·`.dll` 실행에 쓰는 dotnet |
| `HealthCheckIntervalSeconds`, `HealthCheckTimeoutSeconds` | `10`, `3` | 상태 감시 주기·제한 시간 |
| `DefaultRequestTimeoutSeconds`, `MaxRequestTimeoutSeconds` | `30`, `300` | 요청 제한 시간 기본값·상한 |
| `MaxResponseBytes` | `10485760` | 거래 응답 최대 크기(중개는 스트리밍이라 적용하지 않음) |
| `BuildTimeoutSeconds` | `300` | Source 빌드 제한 시간 |
| `MaxLogLines` | `2000` | 로그 조회 최대 줄 수 |
| `TransactionManagementActions` | 8개 동작 전체 | 거래(`<management>`)로 허용할 관리 동작 |

관제 화면은 관리 REST를 직접 호출하므로 모듈 인증을 따릅니다. ack와 같은 PC의 브라우저에서는 바로 동작하고, 다른 PC에서 쓰려면 그 PC의 IP를 `AllowClientIP`에 추가해야 합니다(그 밖에는 401). `AuthorizationKey`는 화면 스크립트에 넣지 마세요. 리버스 프록시를 거치면 전달 헤더가 붙어 같은 PC 요청으로 보지 않습니다.

관리 동작을 거래(`<management>`)로 실행한다면 transact `UseApiAuthorize`와 거래 계약 `Authorize`·Roles로 보호하고, 필요하면 `TransactionManagementActions`를 `["list","status","logs"]`처럼 줄이세요. 기본 설정에서는 `Authorize: true`가 강제되지 않습니다.

## 서버 규약 (Templates/todo-api)

- `#:sdk Microsoft.NET.Sdk.Web`, `#:property TargetFramework=net10.0`(SDK가 더 높아도 런타임 10 대상)
- `ContentRootPath = AppContext.BaseDirectory`로 실행 위치와 무관하게 `appsettings.json`을 읽습니다.
- `/health/live`, `/health/ready`(준비 전·drain·종료 중 503, `checks[0].description`에 단계), `/admin/status|drain|resume|stop`(`X-Admin-Token`, 토큰이 비면 루프백만 허용)
- `ApiBridge:LogFile`이 있으면 파일 로그를 남기고, `X-HandStack-GlobalID`를 응답 헤더와 요청 로그에 남깁니다.
- 업무 API는 `/api/` 아래에 두고, 오류는 `{"error": "..."}`, 목록은 JSON 배열로 반환합니다.
- `Shutdown:TimeoutSeconds`(20)는 서버 정의 `StopTimeoutSeconds`(30)보다 짧게 둡니다.

## 빌드와 실행

```bash
dotnet build 2.Modules/apibridge/apibridge.csproj -c Debug
%HANDSTACK_HOME%/app/ack --port=8421 --modules=wwwroot,transact,dbclient,apibridge
```

PostBuild는 `%HANDSTACK_HOME%/modules/apibridge`를 지우고 빌드 결과로 다시 채웁니다. 실행 로그는 `../log/apibridge/servers/{ServerID}/`에 남습니다.
