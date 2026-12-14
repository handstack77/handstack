# handsonapp CLI

`handsonapp`은 모듈 개발용 로컬 호스트 + 계약 파일 동기화 도구입니다.

- 현재 작업 디렉터리의 `wwwroot`, `contracts`를 감시
- 필요 시 `HANDSTACK_HOME` 경로로 파일 복사 동기화
- 필요 시 HandStack 서버 URL로 변경 파일 업로드 동기화

## 사전 조건

- .NET SDK 10.0+
- 실행 기준 디렉터리에 아래 폴더 존재
  - `wwwroot`
  - `contracts`

선택 조건:

- 로컬 파일 복사 동기화 사용 시: `HANDSTACK_HOME` 또는 `--handstackPath` 설정
- URL 업로드 동기화 사용 시: `--handstackUrl`, `--hostAccessID` 설정

## 설정 우선순위

1. CLI 인자
2. `appsettings.json`
3. 환경 변수(`HANDSTACK_HOME` 등)

## appsettings.json 주요 키

- `SyncModuleName`
- `Port`
- `UseContractFileSync`
- `UseContractUrlSync`
- `HandStackUrl`
- `HandStackHostAccessID`

## 빌드

```powershell
dotnet build .\handsonapp\handsonapp.csproj
```

## 실행

```powershell
dotnet run --project .\handsonapp -- [options]
```

배포 실행 파일:

```powershell
handsonapp [options]
```

## 옵션

- `--debug`: 시작 전 10초 대기
- `--port <int>`: 서비스 포트
- `--moduleID <string>`: 동기화 대상 모듈 ID
- `--handstackPath <path>`: HandStack 홈 경로
- `--contractFileSync <true|false>`: 파일 복사 동기화 사용
- `--contractUrlSync <true|false>`: HTTP 업로드 동기화 사용
- `--handstackUrl <url>`: 업로드 엔드포인트
- `--hostAccessID <string>`: 업로드 요청 헤더(`hostAccessID`). 평문이 아니라 ack의 `HostAccessID` SHA-256 해시를 넣습니다([관리 API 키](../../../1.WebHost/ack/README.md#관리-api-키-hostaccessid-해시))
- `--workingDirectory <path>`: 실행 기준 디렉터리

## 실행 예시

```powershell
handsonapp --workingDirectory C:/projects/mymodule --moduleID wwwroot --port 8090
handsonapp --moduleID wwwroot --contractFileSync true --handstackPath C:/build/handstack
handsonapp --moduleID wwwroot --contractUrlSync true --handstackUrl http://localhost:8421/contractsync --hostAccessID <HOST_ACCESS_ID_HASH>
```

## 동기화 대상 파일 패턴

- `contracts/dbclient`: `*.xml|*.dbc`
- `contracts/graphclient`: `*.xml|*.cyp`
- `contracts/function`: `*.xml|*.fnc|featureMain.cs|featureMain.js|featureMain.py|featureMeta.json|featureSQL.xml`
- `contracts/transact`: `*.json|*.txn`
- `contracts/command`: `*.xml|*.bas`
- `contracts/prompter`: `*.xml|*.pmt`
- `contracts/repository`: `*.json|*.rpo`
- `wwwroot/<moduleID>`: `*.html|*.css|*.js|*.json`

URL 업로드 시 `contractType`에는 위 디렉터리 이름을 전송합니다. `ack`와 `rdy`의 `/contractsync`는 이 8종을 허용하며, 계약 파일은 `<HANDSTACK_HOME>/modules/<moduleID>/Contracts/<contractType>`와 `<HANDSTACK_HOME>/contracts/<contractType>`에 함께 반영합니다. `wwwroot` 자산은 모듈의 `wwwroot/<moduleID>` 경로에 반영합니다. `rdy`는 `<HANDSTACK_HOME>/modules` 대신 `AppSettings:LoadModuleBasePath` 아래 모듈 폴더에 반영합니다. 서버에 없는 모듈이나 경로 문자가 든 `moduleID`는 `400`으로 거부합니다.

변경 처리 중 예외(대상 파일 잠금, 서버 연결 실패 등)는 콘솔에 오류를 출력하고 해당 변경만 건너뜁니다. 감시와 프로세스는 계속 동작합니다. 복사와 업로드는 원본을 공유 읽기로 열어 편집기가 쓰는 중인 파일도 처리합니다. 한 변경의 처리 단계(삭제 또는 모듈·`contracts` 복사, 업로드) 중 하나에서 삭제가 실패하면 뒤 단계는 실행하지 않습니다.

## 참고 스크립트

- `run.bat`: 개발 실행 흐름 예시(사전 계약 정리 포함)
- `publish.bat`, `publish.sh`: 단일 파일 publish 예시
- `start.bat`: 실행 파일 호출 예시
