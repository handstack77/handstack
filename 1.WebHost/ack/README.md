# ack 서버 운영 가이드

`ack`는 HandStack의 메인 웹 호스트 서버입니다. 이 문서는 `ack`의 실행, 환경설정, Docker 운영, 점검/장애 대응 절차를 정리합니다.

## 1) 위치와 역할

- 프로젝트 경로: `1.WebHost/ack`
- 실행 파일(배포 기준): `${HANDSTACK_HOME}/app/ack` 또는 `${HANDSTACK_HOME}/app/ack.dll`
- 기본 포트: `8421`

## 2) 사전 조건

- .NET SDK `10.0` 이상
- `HANDSTACK_HOME` 환경 변수 설정
- (선택) `HANDSTACK_SRC` 환경 변수 설정

예시 (PowerShell):

```powershell
$env:HANDSTACK_SRC='C:\projects\handstack77\handstack'
$env:HANDSTACK_HOME='C:\projects\handstack77\build\handstack'
```

## 3) 실행/중지

로컬 실행:

```powershell
dotnet run --project 1.WebHost/ack/ack.csproj
```

옵션 실행:

```powershell
dotnet run --project 1.WebHost/ack/ack.csproj -- --port=8421 --modules=wwwroot,transact,dbclient,function
```

`handstack` CLI로 실행/중지:

```powershell
handstack start --ack=%HANDSTACK_HOME%/app/ack.exe --arguments="--port=8421"
handstack stop --port=8421
```

직접 종료 API:

```powershell
curl "http://localhost:8421/stop?hostAccessID=<HOST_ACCESS_ID_HASH>"
```

`/stop`은 응답(`stop`)을 보낸 뒤 정상 종료를 시작합니다. 진행 중인 요청이 끝나기를 최대 25초 기다리며 로그를 플러시하고 종료 코드 `0`으로 끝납니다. 30초 안에 프로세스가 끝나지 않으면 강제 종료합니다. Ctrl+C, `SIGTERM`, `SIGINT`도 같은 경로입니다. `handstack stop`은 프로세스를 바로 종료하므로 로그 플러시와 진행 중 요청 완료를 보장하지 않습니다.

## 4) 주요 런타임 옵션

- `--port`: 수신 포트 (기본값 `8421`)
- `--modules`: 시작 시 로드할 모듈 목록
- `--key`, `--appsettings`: 암호화된 설정 입력 시 사용
- `--showenv`: 시작 시 적용 환경 설정 출력
- `--debug`, `--delay`: 디버깅 지연 실행

시작에 실패하면 종료 코드 `-1`을 반환합니다(Linux·Docker에서는 `255`). 잘못된 실행 인자, `appsettings.json` 누락·파싱 오류, 수신 포트 사용 중, 호스트 구성 예외가 해당합니다. 로거 구성 전의 실패는 표준 오류에 `프로그램 실행 중 오류가 발생했습니다: <예외 종류>: <메시지>`를 출력합니다. systemd `Restart=on-failure`, Docker `restart: on-failure`, `docker inspect`의 `ExitCode`로 시작 실패를 감지할 수 있습니다.

같은 `HANDSTACK_HOME`(`EntryBasePath`의 부모 폴더)을 쓰는 `ack`·`rdy`는 한 번에 하나만 실행할 수 있습니다. 시작할 때 `HANDSTACK_HOME/ack.lock`을 배타적으로 열어 프로세스가 끝날 때까지 유지하며, 이미 열려 있으면 로그에 `[HostHomeGuard]` 오류를 남기고 시작에 실패합니다(종료 코드 `-1`). 프로세스가 죽으면 OS가 잠금을 해제하므로 파일이 남아 있어도 다시 시작할 수 있습니다. 포트만 달리해 여러 `ack`를 띄우려면 서로 다른 `HANDSTACK_HOME`(별도 `app` 폴더 구조)을 사용하세요. `AppSettings:IsModulePurgeContract`가 `true`이면 시작할 때 `HANDSTACK_HOME/contracts`의 내용을 비우는데, 대상이 `EntryBasePath/../contracts`와 정확히 같은 `contracts` 폴더가 아니거나 그 폴더가 심볼릭 링크·정션이거나 `HANDSTACK_HOME`이 파일 시스템 루트이면 아무것도 지우지 않고 시작에 실패합니다.

## 5) 환경설정

기본 설정 파일:

- `1.WebHost/ack/appsettings.json`

로컬 런타임에 `handstack configuration --appsettings=ack.localhost.json`을 적용할 때는 `1.WebHost/ack/Settings`의 프리셋을 사용합니다. localhost 프리셋은 다음 원본과 동일하게 유지합니다.

- `Settings/ack.localhost.json` → `1.WebHost/ack/appsettings.json`
- `Settings/modules/ack.<module>.localhost.json` → `2.Modules/<module>/module.json`
- `Settings/nodeconfigs/ack.localhost.json` → `2.Modules/function/node.config.json`
- `Settings/synconfigs/ack.localhost.json` → `2.Modules/wwwroot/wwwroot/syn.config.json`

서버 환경 프리셋은 대응하는 `.localhost.json`과 동일한 파일 집합과 설정을 사용하되, HTTP/HTTPS 루프백 주소의 `localhost`, `127.0.0.1`, `0.0.0.0` 호스트를 다음 기본 URL로 바꿉니다.

업무 데모용 데이터 원본 `DEMODB`, `DEMOFN`은 학습용이므로 localhost 프리셋에만 있고 서버 환경 프리셋에는 넣지 않습니다.

| 파일 접미어 | 기본 URL | `AppSettings:RunningEnvironment` |
|---|---|---|
| `.development.json` | `http://dev.example-domain.com` | `D` |
| `.test.json` | `https://test.example-domain.com` | `T` |
| `.staging.json` | `https://staging.example-domain.com` | `S` |
| `.production.json` | `https://app.example-domain.com` | `P` |

포트와 경로는 유지하며 데이터베이스 호스트처럼 웹 URL이 아닌 값은 바꾸지 않습니다. ack 런타임은 `D`(Development), `S`(Staging), `P`(Production), `T`(Test)를 지원하며, 그 밖의 값은 `D`로 처리합니다. 개발 자동 로그인은 `D`에서만 허용합니다.

모듈 프리셋은 현재 솔루션의 `command`, `dbclient`, `forwarder`, `function`, `graphclient`, `logger`, `prompter`, `repository`, `transact`, `wwwroot`만 제공합니다. 솔루션에 프로젝트와 `module.json`이 없는 모듈은 모든 환경 프리셋에서 제외합니다.

주요 설정 항목:

- `AppSettings:HostAccessID`: 관리 API 인증 키 원본 값. 설치별 값을 설정하세요. 기본값(`HANDSTACK_HOSTACCESSID`)이나 빈 값이면 이 호스트의 머신 ID에서 키를 유도하며 시작 시 경고를 남깁니다([관리 API 키](#관리-api-키-hostaccessid-해시))
- `AppSettings:LoadModules`: 초기 로드 모듈
- `AppSettings:LoadModuleBasePath`: 모듈 기본 경로
- `AppSettings:ContractRequestPath`: 계약 파일 요청 경로
- `AppSettings:WebHostRootPath`: 정적 파일(`wwwroot`) 제공 경로 재정의(선택, 기본값은 `EntryBasePath/wwwroot`). 기본 문서(`index.html`)도 이 경로에서 찾습니다.
- `contenttype.json`: 정적 파일 MIME 타입을 추가하는 선택 파일(`EntryBasePath`의 `contenttype.json`, 없으면 `wwwroot/contenttype.json`). `{ "apk": "application/vnd.android.package-archive" }`처럼 확장자를 키로 쓰며 앞의 `.`은 생략해도 됩니다.
- `AppSettings:DefaultCulture`: 프로세스 기본 문화권(날짜·숫자 서식). 기동 시 한 번 적용하며 기본값은 `ko-KR`입니다. 요청마다 바꾸지 않고, 존재하지 않는 이름이면 경고만 남기고 OS 문화권을 유지합니다.
- `AppSettings:IsEnabledCSP`: `content-security-policy.txt` 기반 CSP 적용 여부(기본값 `false`)
- `AppSettings:Security:XFrameOptions`: `X-Frame-Options` 응답 헤더 값(기본값 `SAMEORIGIN`)
- `AppSettings:CookieSameSite`: 인증 쿠키의 `SameSite` 값(`Lax` | `Strict` | `None` | `Unspecified`, 기본값 `Lax`). 잘못된 값은 `Lax`로 처리하며 프로세스 재시작 후 반영한다. 쿠키 정책(`CookiePolicyOptions.MinimumSameSitePolicy`)이 `Lax`이므로 `None`과 `Unspecified`는 응답에서 `Lax`로 올라간다. 인증 쿠키 옵션(`SameSite`, `Secure`, `HttpOnly`, 슬라이딩 만료, 로그인·로그아웃 경로)은 인증 스킴(`<CookiePrefixName>.AuthenticationScheme`)에 직접 설정한다.
- `Serilog:WriteTo`: 로그 출력 경로/형식

주요 환경 변수:

- `HANDSTACK_HOME`: HandStack 홈 경로
- `ACK_ENVIRONMENT`: `appsettings.{환경}.json` 로드에 사용
- `ASPNETCORE_ENVIRONMENT`: ASP.NET Core 환경

환경 변수 오버라이드 예시:

```powershell
$env:AppSettings__HostAccessID='<16자 이상의 설치별 난수 값>'
$env:AppSettings__RunningEnvironment='P'
```

Windows에서는 시작할 때 레지스트리의 Machine, User 환경 변수를 프로세스 환경 변수에 덮어씁니다. 같은 이름이면 User 값이 우선하고 `Path`는 `Machine;User`로 합칩니다. 프로세스에 직접 준 값이나 `.env` 값도 레지스트리에 같은 이름이 있으면 레지스트리 값으로 바뀌므로, 프로세스 값을 쓰려면 레지스트리에 같은 이름을 두지 마세요. 반영하지 못한 변수는 표준 오류에 경고를 출력합니다.

경로 값의 환경 변수 치환:

- `appsettings.json`의 `LoadModuleBasePath`, `WebHostRootPath`와 `module.json`의 계약·로그·저장소 경로(예: `ContractBasePath`, `ModuleBasePath`, `ModuleLogFilePath`)는 `GlobalConfiguration.GetBaseDirectoryPath`/`GetBaseFilePath`에서 `%NAME%`, `$NAME`, `${NAME}` 표기를 환경 변수 값으로 치환합니다. 예: `%HANDSTACK_SRC%/modules/academy/Contracts/repository`
- 변수가 없거나 값이 비어 있으면 표기를 치환하지 않고 그대로 두며 `[GlobalConfiguration/ExpandPathVariables] 환경변수 치환 실패` 경고 로그를 남깁니다. 이때 값은 `.`으로 시작하지 않는 상대경로로 취급되어 `ack` 작업 디렉터리(`app`) 아래에 `%NAME%` 이름의 폴더가 만들어질 수 있으므로, 이 경고가 보이면 변수가 `ack.exe` 프로세스 환경에 전달됐는지 먼저 확인하세요. 변수는 부모 프로세스(agent, 서비스, 작업 스케줄러, 터미널)가 시작될 때의 환경을 상속하므로 변수를 등록한 뒤 부모부터 재시작해야 합니다.

### 5.1 설정 파일 실시간 반영

`AppSettings:IsConfigurationWatching=true`이면 `ack`는 실행 중 기본 `appsettings.json` 파일 변경을 감시합니다. 파일이 변경되면 `AppSettings` 하위 설정 중 런타임 반영이 안전한 항목만 즉시 적용하고, 재시작이 필요한 항목은 적용하지 않고 로그에 남깁니다. 기본값은 `false`입니다.

실시간 반영 대상:

- `AppSettings:BusinessServerUrl`
- `AppSettings:FindGlobalIDServer`
- `AppSettings:HostAccessID`
- `AppSettings:ContractRequestPath`
- `AppSettings:StaticFileCacheMaxAge`
- `AppSettings:WithOnlyIPs`
- `AppSettings:IsPermissionRoles`
- `AppSettings:PermissionRoles`

운영 주의:

- 검증은 전체를 먼저 한 뒤 적용합니다. 값 하나라도 형식이 틀리면 어떤 키도 적용하거나 저장하지 않습니다(`POST /globalconfiguration/apply`는 `400`과 오류 목록, 파일 감시는 경고 로그). 파일 감시는 기준을 갱신하지 않으므로 파일을 고치면 밀린 변경을 함께 다시 시도합니다.
- `IsExceptionDetailText`, `CookiePrefixName`, `UserSignExpire`는 시작 시 만드는 인증 쿠키 옵션과 예외 페이지 구성에 쓰이므로 실시간 반영 대상이 아닙니다. 값은 저장되고 재시작 후 반영되며 API 응답의 `restartRequiredKeys`에 표시됩니다.
- `StaticFileCacheMaxAge`는 시작 시에도 `AppSettings` 값을 읽습니다(기본 `0`). `HostAccessID`는 실시간 반영할 때 입력한 값을 그대로 쓰므로 시작 시 SHA-256으로 바꾼 값과 달라질 수 있습니다.
- `appsettings` 감시 대상은 기본 `appsettings.json`입니다. `appsettings.{ACK_ENVIRONMENT}.json`, 환경 변수 변경은 자동 감시하지 않습니다.
- `AppSettings:LoadModules`, CORS, Proxy, Compression, Session, License, 경로/모듈 로딩 관련 설정은 프로세스 재시작 후 반영합니다.
- 설정 키 삭제는 런타임 기본값을 추정하지 않습니다. 삭제된 키는 로그에 남기고 재시작 후 최종 반영합니다.
- JSON 저장 중 일시적으로 파일이 잠기거나 잘못된 JSON이 기록되면 경고 로그를 남기고 다음 정상 변경을 다시 감시합니다.

로드된 모듈의 `module.json`도 감시합니다. 파일이 변경되면 해당 모듈 Assembly의 `ModuleConfigJson`으로 다시 읽고, 같은 모듈의 `ModuleConfiguration` 정적 필드에 이름과 타입이 일치하는 값을 반영합니다.

`dbclient.DataSource`, `prompter.LLMSource`, `function.FunctionSource`, `graphclient.GraphDataSource`는 데이터 원본 매핑 캐시까지 함께 다시 만듭니다. 새 목록 전체를 먼저 검증하고 성공한 경우에만 기존 캐시를 비운 뒤 한 번에 교체하므로 교체 완료 후 시작하는 요청부터 새 설정을 사용합니다. 변환이나 복호화에 실패하면 오류를 기록하고 이전 설정과 캐시를 유지합니다. `rdy`도 같은 모듈 설정 감시와 캐시 교체 동작을 사용합니다.

모듈 설정 운영 주의:

- `ModuleConfig:EventAction`, `ModuleConfig:SubscribeAction`은 호스트의 모듈 MediatR 설정에도 함께 반영됩니다.
- `ModuleConfiguration`에 대응 필드가 없거나 타입 변환이 필요한 항목은 재시작 필요 로그로 남깁니다.
- ASP.NET 미들웨어, DI 등록, 이미 시작된 HostedService, 새 모듈 추가/삭제, 어셈블리 로딩 관련 변경은 프로세스 재시작 후 반영합니다.
- 감시 대상은 현재 `ack` 프로세스가 로드한 모듈의 `ModuleSettingFilePath`입니다. `AppSettings:LoadModules` 변경으로 새 모듈을 로드하려면 재시작해야 합니다.
- 데이터 원본 캐시를 이미 조회한 진행 중 요청은 이전 매핑으로 완료될 수 있습니다. 빈 데이터 원본 배열은 정상 설정으로 간주하여 해당 캐시를 비웁니다.

### 5.2 Content-Security-Policy 실시간 반영

`AppSettings:IsEnabledCSP` 기본값은 `false`이며, 이 경우 CSP 파일을 읽지 않고 `Content-Security-Policy` 응답 헤더도 추가하지 않습니다. `true`로 설정하면 `EntryBasePath/content-security-policy.txt`(배포 기본 구조에서는 `${HANDSTACK_HOME}/app/content-security-policy.txt`)에 작성한 CSP 값을 시작 시 읽어 `Content-Security-Policy` 응답 헤더에 적용합니다. 호스트 실행 중 파일을 생성·수정·이름 변경·삭제해도 자동으로 다시 읽으며, 파일을 삭제하거나 빈 값으로 저장하면 CSP 헤더를 더 이상 추가하지 않습니다. 이 감시는 `AppSettings:IsConfigurationWatching` 설정과 관계없이 `AppSettings:IsEnabledCSP`가 `true`일 때만 동작합니다.

브라우저에서 외부 API를 `fetch`로 호출하면 해당 도메인을 `connect-src`에 명시해야 합니다. 기본 정책은 공인 IP 조회를 위해 `https://api.ipify.org`를 허용합니다.

### 5.3 모듈 DLL 로딩

`ack`는 선택된 모든 모듈의 의존성 탐색 경로를 먼저 등록하고, 각 모듈의 `<ModuleID>.dll`을 `AssemblyLoadContext.Default`에 로드합니다. 모듈 폴더의 모든 DLL을 시작 시 미리 로드하지 않습니다. `IsBundledWithHost=true`이면 기존처럼 호스트 실행 디렉터리의 모듈 DLL을 사용합니다.

관리 DLL의 의존성은 실제 참조 또는 `Assembly.Load` 요청이 발생할 때 다음 순서로 해석합니다.

1. .NET의 기본 탐색으로 이미 로드된 어셈블리와 호스트·프레임워크 의존성을 사용합니다.
2. 선택된 모듈들의 루트에서 요청한 이름의 DLL을 찾습니다. 위성 리소스는 문화권 하위 폴더도 확인합니다.
3. 찾지 못하면 모듈별로 한 번만 파일 경로 색인을 만들어 기존 하위 폴더 배치를 지원합니다. 이때도 요청한 DLL만 로드합니다.

모듈 루트의 진입 DLL이 없으면 하위 폴더에서도 찾습니다. `LoadPassAssemblyPath`의 개별 파일 및 `/**` 제외 규칙과 `runtimes` 디렉터리의 관리 DLL 탐색 제외를 유지합니다. 하위 폴더 색인을 만들 때 디렉터리 링크·정션은 따라가지 않습니다. 네이티브 DLL은 이 관리 어셈블리 로더의 대상이 아닙니다.

모든 모듈은 기존처럼 기본 로드 컨텍스트를 공유합니다. 같은 이름의 라이브러리는 호환 가능한 버전으로 맞춰 배포해야 하며, 여러 후보가 있으면 모듈 루트의 후보를 먼저 확인합니다. DLL 추가·교체 및 로딩 설정 변경은 프로세스 재시작 후 반영합니다. 의존 DLL의 누락이나 버전 문제는 해당 기능을 처음 호출할 때 드러날 수 있으므로 배포 검증에는 `/checkip`와 함께 사용하는 모듈 API 및 동적 C# 함수 실행을 포함합니다.

`--modules` 또는 `AppSettings:LoadModules`로 요청한 모듈이 하나라도 로드되지 않으면(모듈 폴더나 `module.json` 없음, 이름 오타, `<ModuleID>.dll` 없음, `ModuleID`와 어셈블리 이름 불일치) 시작을 중단합니다. 로드하지 못한 모듈마다 `LoadModule: <이름> 요청했지만 로드되지 않았습니다` 오류를 남기고, 종료 코드는 `-1`, 표준 오류에는 `로드하지 못한 모듈: <이름 목록>`이 출력됩니다. 일부 모듈 없이 띄우려면 `--modules`에 필요한 모듈만 지정하세요. `build.ps1`·`build.bat`·`build.sh`는 모두 `forwarder`를 빌드하므로 기본 `LoadModules` 10개가 설치됩니다.

`LoadModules` 항목은 `모듈명|설정URI` 형식도 지원합니다. `|` 앞이 모듈 폴더 이름이고 뒤가 `module.json` 대신 읽을 http(s) 주소 또는 파일 경로입니다. http(s) 응답은 3초 안에 와야 하며 `Key`, `Value`, `IsEncryption`을 가진 JSON이고, `IsEncryption`이 `Y`이면 `Key`로 `Value`를 복호화합니다. 조회에 실패하면 위 모듈 로드 실패로 처리합니다. 받은 설정은 `LoadPassAssemblyPath`를 포함해 그대로 신뢰하므로 신뢰할 수 있는 HTTPS 주소만 쓰세요.

이 로딩 방식은 `ack`에 적용됩니다. `rdy`는 정적으로 결합한 모듈과 `IsBundledWithHost`인 모듈만 로드하고 모듈 폴더의 DLL을 동적으로 읽지 않습니다. 요청한 모듈이 로드되지 않으면(정적 목록에 없는 모듈 포함) `ack`와 같은 방식으로 시작을 중단합니다(정적으로 결합한 모듈은 DLL 존재를 확인하지 않습니다).

사용자 정의 모듈에서 `AppDomain.CurrentDomain.GetAssemblies()`나 `Reflector.GetTypeFromName()`으로 참조되지 않은 DLL의 타입을 찾는 경우, 먼저 `Assembly.Load("어셈블리이름")`으로 해당 DLL을 명시적으로 로드합니다. 파일을 모듈 폴더에 배치하는 것만으로 선행 로드되지는 않습니다.

### 5.4 정적 파일 경로 캐시

`ack`·`rdy`의 호스트 정적 루트와 `wwwroot` 모듈은 공통 `CaseInsensitiveStaticFileMiddleware`로 마지막 파일명(또는 마지막 디렉터리명)의 대소문자를 보정합니다. 상위 디렉터리의 대소문자는 기존 파일 시스템 규칙을 따릅니다.

- GET/HEAD 요청을 대상으로 하며, `/api/` 세그먼트가 있거나 `/api`로 끝나는 경로, 이미 동적 엔드포인트가 선택된 요청, `/`로 끝나는 경로는 탐색을 건너뜁니다. API 경로 비교는 대소문자를 구분하지 않습니다.
- 확장자 없는 정적 파일도 지원합니다. 요청 경로별 실제 경로와 미존재 결과를 미들웨어 인스턴스마다 최대 4,096개, 항목당 최대 10분간 캐시합니다.
- 파일 생성·수정·삭제·이름 변경을 감지하면 해당 정적 루트의 경로 캐시를 무효화합니다. 파일 변경 알림이 지연되거나 누락되더라도 항목 만료 후 다음 요청에서 다시 조회합니다.
- 파일 내용 제공, HTTP 캐시 헤더와 IP 접근 제어는 기존 정적 파일 파이프라인에서 처리합니다. 호스트 종료 시 경로 캐시와 파일 감시 리소스를 해제합니다.

네트워크 공유나 컨테이너 파일 시스템에서 변경 알림이 불안정하면 `DOTNET_USE_POLLING_FILE_WATCHER=1`을 설정하여 재시작할 수 있습니다. 폴링 환경에서는 파일 변경 반영에 지연이 생길 수 있습니다.

### 5.5 OS별 설정 파일

실행 중인 OS에 맞는 설정 파일이 있으면 기본 설정 위에 덮어씁니다. 같은 키를 Windows, Ubuntu, macOS에서 다르게 써야 할 때(경로, 인증서, 외부 주소 등) 사용합니다. 파일이 없으면 기본 설정을 그대로 사용합니다.

| 대상 | 기본 파일 | OS별 파일 (실행 OS의 파일 하나만 사용) |
| ---- | --------- | -------------------------------------- |
| 호스트(`ack`, `rdy`) | `appsettings.json` | `appsettings.windows.json`, `appsettings.linux.json`, `appsettings.macos.json` |
| 모듈 | `module.json` | 같은 폴더의 `module.windows.json`, `module.linux.json`, `module.macos.json` |

- OS별 파일은 프로그램이 시작할 때 **한 번만** 읽습니다. 실행 중에 파일을 바꾸거나 새로 만들어도 반영하지 않으며 재시작이 필요합니다.
- 객체는 키 단위로 병합하고, 값과 **배열은 OS별 파일의 값으로 교체**합니다. 배열은 인덱스별 병합이 아니라 통째로 바뀌므로 `LoadModules`, `WithOrigins`, `Serilog:WriteTo`, `ContractBasePath`, `DataSource` 같은 배열은 OS별 파일에 전체 항목을 적습니다. 키 이름의 대소문자는 구분하지 않고, `null`도 덮어씁니다.
- 호스트는 `appsettings.json` 바로 뒤에 적용하므로 `appsettings.{ACK_ENVIRONMENT}.json`, 환경 변수, 명령행 값이 있으면 그 값이 우선합니다. `ack`와 `rdy`는 설정을 두 번(시작 설정, 호스트 설정) 만들며 둘 다 같은 규칙을 적용합니다.
- OS별 파일이 있는 호스트는 `appsettings.json`의 파일 변경 자동 다시 읽기(호스트 구성)가 동작하지 않습니다. `AppSettings:IsConfigurationWatching`과 모듈 설정 감시는 병합된 값으로 비교하고 반영하므로, OS별 파일이 덮어쓴 키는 기본 파일에서 값을 바꿔도 OS별 파일의 값이 유지됩니다.
- 런타임 설정 저장과 `agent`의 설정 편집은 기본 파일(`appsettings.json`, `module.json`)에만 기록하고 OS별 파일은 수정하지 않습니다. OS별 파일이 덮어쓰는 키는 저장한 값과 실제 적용 값이 다를 수 있습니다.
- 원격 설정(`ModuleConfigurationUrl`로 받는 `module.json`)에는 적용하지 않습니다.
- OS별 파일의 JSON 형식이 잘못되면 시작할 때 오류로 중단합니다.
- 빌드 출력에는 기본 파일과 같은 규칙으로 포함되고, `rdy` 게시에서는 정적 모듈의 `module.{os}.json`을 `module.json`과 같이 제외합니다. `rdy/task.ps1`의 포트 일괄 변경은 OS별 파일도 함께 치환합니다.
- 현재 `agent`, `deploy`, `forbes`는 `HandStack.Web`을 참조하지 않아 적용하지 않았습니다.

예) Ubuntu에서만 로그 경로와 로드 모듈을 바꾸는 `appsettings.linux.json`

```json
{
    "AppSettings": {
        "LoadModules": ["wwwroot", "transact", "dbclient"]
    },
    "Serilog": {
        "WriteTo": [
            { "Name": "Console" },
            { "Name": "File", "Args": { "path": "/var/log/handstack/app.log", "rollingInterval": "Day" } }
        ]
    }
}
```

예) Ubuntu에서만 계약 경로를 바꾸는 `module.linux.json` (배열이므로 `ContractBasePath` 항목 전체를 적습니다)

```json
{
    "ModuleConfig": {
        "ContractBasePath": ["/var/handstack/contracts/dbclient"]
    }
}
```

### PermissionRoles 접근 제어

`AppSettings:IsPermissionRoles`가 `true`면 `wwwroot` 계약 화면(`/view/...`)과 `transact` 거래·워크플로가 `PermissionRoles` 규칙을 검사합니다.

- 역할은 서명된 인증 티켓(`<CookiePrefixName>.AuthenticationScheme`)의 `ApplicationRoleID` 클레임에서 읽고, 이 클레임이 없으면 `Roles` 클레임을 씁니다. 값이 쉼표로 여러 개면 하나만 맞아도 됩니다. `<CookiePrefixName>.Member` 쿠키는 화면 표시용이며 권한 판정에 쓰지 않습니다.
- 티켓이 없으면 `<CookiePrefixName>.BearerToken` 쿠키를 검증해 티켓을 발급합니다. 같은 `HostAccessID`로 발급했고, `Policy.VerifyTokenID`가 맞고, 만료 전(`ExpiredAt`, 없으면 `CreatedAt`부터 1일)이어야 합니다. 클라이언트 IP는 비교하지 않습니다.
- `ApplicationRoleID`를 쓰는 로그인 코드는 티켓 클레임과 `BearerToken.Policy.Claims`에 함께 넣어야 합니다. 토큰에 이 클레임이 없으면 `BearerToken.Policy.Roles`를 역할로 씁니다. `VerifyTokenID`는 이 값을 비운 채 직렬화한 토큰 JSON의 SHA-256입니다.
- 여러 서버에서 같은 로그인을 쓰려면 모든 서버의 `AppSettings:HostAccessID`에 같은 값을 직접 설정합니다. 기본값이면 장비마다 다른 키가 됩니다.
- `[AuthorizeUser]` 요청도 같은 방식으로 인증합니다.
- 규칙의 ID는 정규식이며 부분 일치합니다. `TST010` 규칙은 `TST0100`에도 맞습니다.
- `wwwroot` 규칙은 URL `/view/{ProjectID}/{TransactionID}`와 비교합니다. URL에 ApplicationID가 없으므로 `ApplicationID`에 `HDS` 같은 값을 적으면 맞지 않습니다. 세 ID를 모두 비운 규칙은 그 역할에 모든 화면을 허용합니다.

## 6) 헬스체크 및 운영 API

기본 점검:

```powershell
curl -I http://localhost:8421
curl http://localhost:8421/checkip
```

진단 정보:

```powershell
curl "http://localhost:8421/diagnostics?hostAccessID=<HOST_ACCESS_ID_HASH>"
```

런타임 설정 조회/반영:

```powershell
curl "http://localhost:8421/globalconfiguration?hostAccessID=<HOST_ACCESS_ID_HASH>"
curl -X POST "http://localhost:8421/globalconfiguration/apply?hostAccessID=<HOST_ACCESS_ID_HASH>" -H "Content-Type: application/json" -d "{\"values\":{\"AppSettings:IsExceptionDetailText\":true}}"
```

모듈 MediatR 설정 조회/반영:

```powershell
curl "http://localhost:8421/moduleconfiguration/mediatr?hostAccessID=<HOST_ACCESS_ID_HASH>"
curl -X POST "http://localhost:8421/moduleconfiguration/mediatr/wwwroot/apply?hostAccessID=<HOST_ACCESS_ID_HASH>" -H "Content-Type: application/json" -d "{\"eventActions\":[],\"subscribeActions\":[]}"
```

#### 관리 API 키 (HostAccessID 해시)

`HOST_ACCESS_ID_HASH`는 SHA-256 소문자 16진 문자열이며 `AppSettings:HostAccessID`의 평문이 아니라 이 해시를 관리 API에 전달합니다. 해시를 만드는 입력은 설정에 따라 다릅니다. Docker 컨테이너도 같은 규칙입니다.

| `AppSettings:HostAccessID` | 해시의 입력 |
|---|---|
| 설치별 값 | 그 값(평문) |
| `HANDSTACK_HOSTACCESSID`(기본값) 또는 빈 값 | 이 호스트의 머신 ID. 읽지 못하거나 비어 있으면 `HOSTNAME`, 컴퓨터 이름. 시작할 때 경고 로그를 남깁니다 |

머신 ID는 Windows는 `HKLM\SOFTWARE\Microsoft\Cryptography\MachineGuid`, Linux는 `/etc/machine-id`(없으면 `/var/lib/dbus/machine-id`), macOS는 `IOPlatformUUID`입니다. 머신 ID와 호스트명을 모두 읽지 못하면 시작할 때마다 임시 난수 키를 만들며 경고를 남기므로 이때는 `AppSettings:HostAccessID`를 설정해야 관리 API를 쓸 수 있습니다. 이 키는 토큰 키 재료로도 쓰이므로 기본값 설치는 서버마다 키가 달라집니다. 여러 노드가 같은 토큰을 받아야 하면 모든 노드에 같은 `HostAccessID`를 설정하세요. 컨테이너는 호스트명이 컨테이너를 다시 만들 때마다 바뀔 수 있으므로 운영에서는 설치별 값을 설정하세요.

해시 생성 예시 (PowerShell, 두 `$plain` 줄 중 해당하는 한 줄만 사용합니다. 첫 줄은 설치별 값, 둘째 줄은 기본값·빈 값일 때의 Windows 머신 ID입니다):

```powershell
$plain = '<설치별 HostAccessID>'
$plain = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Cryptography').MachineGuid
$bytes = [System.Text.Encoding]::UTF8.GetBytes($plain)
$hash = [System.Security.Cryptography.SHA256]::Create().ComputeHash($bytes)
(-join ($hash | ForEach-Object { $_.ToString('x2') }))
```

주의:

- 이전 기본값의 해시(`HANDSTACK_HOSTACCESSID`의 SHA-256, 저장소에 공개돼 있던 값)는 더 이상 관리 API에서 통하지 않습니다. 기본 설정으로 운영하던 설치는 위 머신 ID 해시로 바꾸거나 설치별 값을 설정하세요. 키가 바뀌므로 이전 키로 발급한 BearerToken도 다시 발급해야 합니다.
- `agent`는 `Targets[*].HostAccessID`가 비어 있으면 같은 방식으로 머신 ID에서 해시를 유도합니다.
- 컨테이너와 운영 설치는 `HostAccessID`에 16자 이상의 설치별 난수 값을 지정하세요. 컨테이너에 값을 지정하지 않으면 머신 ID가 비어 있는 이미지에서는 키가 컨테이너의 실제 호스트명에서 만들어집니다. Docker 기본 호스트명(컨테이너 ID 12자리)은 거래 응답에 나오지 않습니다(응답의 `hostName`은 `AppSettings:HostName` 설정값이며 기본값은 `HOSTNAME`). 그러나 `AppSettings:HostName`을 비우면 실제 호스트명이 응답에 나와 외부에서 키를 계산할 수 있고, `--hostname`으로 알기 쉬운 이름을 지정하면 추측할 수 있습니다. 기본 컨테이너 ID도 48비트라 비밀 값으로는 약합니다. `CHANGE-ME` 같은 예시 문자열도 그대로 키의 입력이 되므로 쓰지 마세요. 현재는 코드에서 강제하지 않습니다.
- `/secrets` 규칙의 `MachineID`로 보내는 값(시작 로그의 `호스트 하드웨어 ID`)은 `HostAccessID` 해시와 다른 값입니다. 머신 ID(읽지 못하면 호스트명)에 `HANDSTACK_HARDWARE_ID:` 접두사를 붙인 SHA-256이며 `HostAccessID` 설정과 무관합니다. 이전 버전에서 `handstack-secrets.json`에 등록한 `MachineID`(`ManagementHost`와 규칙 키)는 새 값으로 바꿔야 합니다. 머신 ID가 비어 있는 컨테이너는 컨테이너를 다시 만들면 값이 바뀔 수 있습니다.
- `/secrets` 조회(`GET`)는 `HandStack-*` 헤더가 `handstack-secrets.json` 규칙과 맞으면 허용합니다. 등록(`POST`)·삭제(`DELETE`)는 헤더 규칙에 더해 관리 키(`hostAccessID` 헤더)가 필요하며 없으면 401입니다. 헤더 값은 호출자가 정하는 식별자이므로 조회 범위는 `WithOnlyIPs`와 네트워크 통제로 제한하세요.
- `handstack-secrets.json`은 빌드 결과에는 포함되지만 `publish` 결과에는 포함되지 않습니다. 서버에는 직접 만들어 두며, 파일이 없으면 시크릿 조회·등록·삭제가 모두 거부됩니다. 이전 배포로 저장소의 기본 파일이 올라간 서버는 값을 바꾸거나 파일을 삭제하세요. `updater`는 이 파일을 덮어쓰거나 삭제하지 않습니다. 이 보호가 없는 이전 `updater`는 변경분 패키지를 적용할 때 서버의 파일을 삭제할 수 있으므로, 먼저 `tools/updater/`를 새 버전으로 교체하거나 패키지를 만들 때 `publish-package`에 `--exclude=**/handstack-secrets.json`을 지정하세요. `1.WebHost/ack/Dockerfile`로 만든 이미지에서도 이 파일을 지우므로 컨테이너에서는 파일을 마운트하거나 복사합니다.

#### 클라이언트 IP 판정

- 판정에는 실제 연결 IP만 씁니다. 클라이언트가 보낸 `X-Forwarded-For`는 직접 읽지 않습니다. 리버스 프록시 뒤에서는 `AppSettings:UseForwardProxy=true`를 설정해야 프록시가 전달한 클라이언트 IP가 반영됩니다. 같은 PC(루프백) 프록시는 기본으로 신뢰하고, 다른 서버의 프록시는 `ForwardProxyIP`에 IP 또는 CIDR로 등록합니다. 설정하지 않으면 모든 요청이 프록시 IP로 보입니다.
- `AppSettings:WithOnlyIPs`에 값이 있으면 정적 파일·API·관리 엔드포인트·허브를 포함한 모든 경로에 적용하고, 목록에 없는 IP는 403입니다. 프록시 헤더가 없는 같은 PC 요청은 목록과 관계없이 통과합니다. 따라서 같은 PC의 리버스 프록시가 `UseForwardProxy` 없이 프록시 헤더도 붙이지 않고 전달하면 외부 요청이 모두 통과하므로 반드시 설정하세요.
- IPv6 연결은 IPv6 주소 그대로 비교합니다(IPv4-mapped 주소만 IPv4로 읽습니다). IPv6 클라이언트를 허용하려면 목록에 IPv6 주소를 적습니다.

#### 모듈 직접 호출 접근 제어

`dbclient`, `graphclient`, `function`, `command`, `prompter`, `repository`(`Refresh`), `logger`(`insert`·`list`·`detail`), `transact`(`has`, `refresh`, `retrieve`, `meta`, `get`, `cache-*`, `ManagedController`)의 직접 호출은 `HandStack.Web.Authorization.ModuleAuthorization.IsAllowed`가 판정하며, 아래 셋 중 하나이면 통과하고 아니면 400(일부 실행 API는 200 + 오류 본문)입니다.

1. **같은 PC 요청**: 연결 IP가 루프백이거나 이 서버의 수신 주소와 같고, `X-Forwarded-For`·`Forwarded`·`X-Real-IP` 등 프록시 헤더가 없는 요청. 키가 필요 없습니다. 같은 PC의 리버스 프록시가 프록시 헤더를 붙이지 않고 전달하면 외부 요청도 여기에 해당하므로 헤더를 전달하도록 설정하세요
2. **`AuthorizationKey` 헤더 일치**: 키는 헤더로만 받고 쿼리·폼 값은 받지 않습니다. 모듈 `module.json`의 `AuthorizationKey`가 비어 있으면 `HostAccessID`에서 유도한 값을 씁니다(`SHA256("HANDSTACK_MODULE_AUTHORIZATION:" + 해시된 HostAccessID)`). 같은 프로세스의 모듈과 `transact`는 같은 값을 쓰므로 설정 없이 동작합니다. 서버가 다르면 `HostAccessID`가 달라 유도 키도 다르므로 서버 간 호출은 양쪽 `AuthorizationKey`를 같은 값으로 명시하세요
3. **`AllowClientIP` 등록 IP**: 기본값은 빈 목록입니다(예전 기본값 `*` 제거). `"*"`를 명시하면 모든 IP를 허용하는 이전 동작이 됩니다. 요청 IP는 아래 "클라이언트 IP 판정" 기준의 연결 IP입니다

`transact`의 `SecurityHardening.LockdownMetadataEndpoints`가 `true`이면 `AllowClientIP`의 `*`만 무시합니다. 출하 `graphclient` 설정의 `AllowClientIP`는 `[]`로 바꿨으므로 이전 설치가 `module.json`에 `["*"]`를 둔 채라면 직접 비우세요. 이 정책은 `forwarder`에는 적용되지 않습니다. `forwarder`는 `AllowClientIP`만 판정합니다(`2.Modules/forwarder/README.md`).

## 7) 로그 확인

`ack`와 `rdy`는 수신 시작 후 시작 완료 요약을 기록합니다. Serilog가 수집한 시작 시점까지의 경고·오류(치명 오류 포함) 건수, 실제 수신 주소 및 와일드카드 수신의 로컬·네트워크 접속 후보를 표시합니다. 초기 로거 구성 전의 콘솔 출력과 별도 로깅 공급자의 이벤트는 집계하지 않으며, 요약 후에도 로그가 이어질 수 있습니다. 네트워크 후보의 외부 접근은 방화벽과 네트워크 설정에 따라 달라집니다.

`AppSettings:UseForwardProxy`가 켜져 있으면 설정된 `ForwardProxyIP` 목록을 표시하고, `WithOrigins`와 `WithOnlyIPs`는 적용 목록이 있을 때 표시합니다. 프록시 IP는 접속 주소가 아니라 신뢰할 프록시 설정입니다. 이 요약은 시작 시점의 스냅샷입니다.


기본 로그 경로:

- `appsettings.json` 기준 `../log/app.log` (일 단위 롤링)
- 배포 구조 기준 실제 경로: `${HANDSTACK_HOME}/log/app*.log`

Windows (PowerShell):

```powershell
Get-ChildItem "$env:HANDSTACK_HOME\\log" -Filter "app*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 3 FullName,LastWriteTime,Length
Get-Content (Get-ChildItem "$env:HANDSTACK_HOME\\log" -Filter "app*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName -Tail 200 -Wait
```

Linux/macOS:

```bash
ls -lt "$HANDSTACK_HOME/log"/app*.log | head -n 3
tail -n 200 -f "$(ls -t "$HANDSTACK_HOME/log"/app*.log | head -n 1)"
```

Docker 로그:

```powershell
docker logs --tail 300 -f handstack-ack
```

## 8) Docker 사용법

관련 파일:

- `1.WebHost/ack/Dockerfile`
- `1.WebHost/ack/docker-compose.yml`
- `1.WebHost/ack/docker-entrypoint.sh`

이미지 빌드:

```powershell
docker build -f 1.WebHost/ack/Dockerfile -t handstack-ack:latest .
```

실행:

```powershell
docker compose -f 1.WebHost/ack/docker-compose.yml up -d --build
```

중지/정리:

```powershell
docker compose -f 1.WebHost/ack/docker-compose.yml down
```

볼륨 공유:

- 컨테이너 `HANDSTACK_HOME`: `/handstack`
- 호스트 공유 경로: `HANDSTACK_HOME_HOST` 환경 변수로 필수 입력

예시:

```powershell
$env:HANDSTACK_HOME_HOST='C:\projects\my-handstack-home'
docker compose -f 1.WebHost/ack/docker-compose.yml up -d --build
```

마운트 확인:

```powershell
docker inspect handstack-ack --format "{{json .Mounts}}"
```

## 9) 장애 대응 Runbook

### 9.1 서버 응답 없음

1. 포트 확인:

```powershell
curl -I http://localhost:8421
```

2. 프로세스/컨테이너 상태 확인:

```powershell
Get-Process ack -ErrorAction SilentlyContinue
docker ps --filter name=handstack-ack
```

3. 로그 확인:

```powershell
docker logs --tail 300 handstack-ack
```

4. 재시작:

```powershell
docker compose -f 1.WebHost/ack/docker-compose.yml restart
```

### 9.2 포트 충돌

1. 충돌 프로세스 확인:

```powershell
netstat -ano | findstr :8421
```

2. 다른 포트로 실행:

```powershell
dotnet run --project 1.WebHost/ack/ack.csproj -- --port=8521
```

3. Docker 포트 매핑 변경 시 `docker-compose.yml`의 `8421:8421` 수정 후 재기동.

### 9.3 관리 API 401 오류

1. 전달한 `hostAccessID`가 SHA-256 해시 문자열인지 확인.
2. `AppSettings:HostAccessID` 원본 변경 여부 확인. 기본값이거나 비어 있으면 이전 기본값의 해시(공개 상수)가 아니라 이 호스트의 머신 ID 해시를 써야 합니다.
3. 컨테이너 재기동 후 재시도:

```powershell
docker compose -f 1.WebHost/ack/docker-compose.yml up -d --build
```

### 9.4 `HANDSTACK_HOME` 관련 오류

증상 예시:

- 로그에 `HANDSTACK_HOME 환경변수 확인 필요` 출력
- 계약 동기화(`/contractsync`) 실패

점검:

```powershell
docker inspect handstack-ack --format "{{json .Mounts}}"
```

조치:

1. 호스트 공유 경로 존재 여부 확인.
2. `HANDSTACK_HOME_HOST` 재설정.
3. `docker compose ... up -d --build` 재실행.

### 9.5 계약 동기화(`/contractsync`) 실패

확인 항목:

1. `AppSettings:UseContractSync=true` 여부
2. `hostAccessID` 값 일치 여부
3. `HANDSTACK_HOME` 경로 유효성
4. 요청 폼 데이터 (`moduleID`, `contractType`, `destFilePath`, `changeType`, `file`)
5. `contractType` 허용값 (`dbclient`, `graphclient`, `function`, `transact`, `command`, `prompter`, `repository`, `wwwroot`)
6. `moduleID`가 영문·숫자·`_`·`-`(마디 사이 `.` 허용)로 된 이름이고 모듈 폴더가 이미 있는지 여부. 아니면 `400`입니다. `ack`는 `<HANDSTACK_HOME>/modules/<moduleID>`, `rdy`는 `AppSettings:LoadModuleBasePath`(기본값 실행 파일 폴더의 `modules`) 아래를 확인하고 그곳에 반영합니다.

## 10) 운영 점검 체크리스트

1. `curl -I http://localhost:8421`가 `200`을 반환하는지 확인
2. 최신 `app*.log`에 치명 오류가 없는지 확인
3. `HANDSTACK_HOME/modules`, `contracts`, `log` 경로 접근 가능 여부 확인
4. 변경 후 `diagnostics`에서 모듈/성능 지표 정상 여부 확인
