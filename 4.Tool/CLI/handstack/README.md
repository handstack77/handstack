# handstack CLI

`handstack`는 HandStack 운영/개발 자동화를 위한 통합 CLI입니다. `ack` 프로세스 제어, 암복호화, 압축, 템플릿 생성, 배치 작업 실행까지 포함합니다.

## 사전 조건

- .NET SDK 10.0+
- `3.Infrastructure/Assemblies/<Configuration>/HandStack.Core.dll` 존재
- 일부 명령(`start`, `startlog`, `configuration`, `purgecontracts`)은 `ack` 경로/환경 필요

## 빌드

```powershell
dotnet build .\handstack\handstack.csproj
```

프로젝트 내 스크립트:

```powershell
.\handstack\build.ps1
```

## 실행

```powershell
dotnet run --project .\handstack -- <command> [options]
```

배포 실행 파일:

```powershell
handstack <command> [options]
```

## 루트 옵션

- `--debug`: 디버거 연결 대기
- `--port`: 루트 실행 시 포트 값(일부 시나리오)
- `--modules`: 로드 모듈 문자열
- `--options`: 명령별 추가 옵션 문자열

## 명령어 요약

| 명령어 | 설명 | 주요 옵션 |
| --- | --- | --- |
| `list` | 실행 중인 `ack` 프로세스 조회 | 없음 |
| `configuration` | ack/모듈 환경 설정 파일 반영 | `--ack`, `--appsettings` |
| `purgecontracts` | 중복 contract 파일 삭제 | `--ack`, `--directory` |
| `encryptcontracts` | Contracts 암호화 | `--file`(DLL), `--directory` |
| `startlog` | ack 시작 명령 문자열만 출력 | `--ack`, `--arguments`, `--appsettings` |
| `start` | ack 프로세스 시작 | `--ack`, `--arguments`, `--appsettings` |
| `stop` | ack 프로세스 종료 | `--pid`, `--port`, `--all` 중 하나 |
| `encrypt` | 값 인코딩/암호화 | `--format`, `--value`, `--key`, `--options` |
| `decrypt` | 값 디코딩/복호화 | `--format`, `--value`, `--key` |
| `contractpack` | Contracts 계약 파일 확장자 변환 | `--directory`, `--options` |
| `compress` | 디렉터리 ZIP 압축 | `--directory`, `--file` |
| `extract` | ZIP 압축 해제 | `--file`, `--directory`, `--options` |
| `create` | 템플릿 ZIP 기반 프로젝트 생성 | `--file`, `--directory`, `--find`, `--replace` |
| `replacetext` | 텍스트 치환 | `--file`, `--find`, `--replace` |
| `task` | `task.json` 정의 배치 실행 | `--file`, `--value` |
| `synusage` | syn 함수/컨트롤 사용량 스캔 | `--directory`, `--value` |
| `publickey` | .NET DLL 공개키 정보 출력 | `--file` |

## encrypt/decrypt format

지원 포맷:

- `base64`
- `suid`
- `sqids`
- `aes256`
- `syn`
- `sha256`
- `connectionstring`

추가 규칙:

- `encrypt --format=base64`에서 `--options=string|file` 지원
- `encrypt --format=suid`에서 `--options=count`로 여러 ID를 한 번에 출력
- `sqids`는 `--key`를 alphabet으로 사용(미지정 시 기본 alphabet)

## 실행 예시

```powershell
handstack list
handstack startlog --ack=%HANDSTACK_HOME%/app/ack.exe --arguments="--modules=wwwroot,transact" --appsettings=ack.localhost.json
handstack start --ack=%HANDSTACK_HOME%/app/ack.exe --arguments="--port=8421"
handstack stop --port=8421
handstack stop --pid=12345
handstack stop --all

handstack encrypt --format=base64 --value="hello"
handstack decrypt --format=base64 --value="aGVsbG8="
handstack encrypt --format=suid --value=N --options=10
handstack encrypt --format=connectionstring --value="Server=..."

handstack compress --directory=C:/tmp/myapp --file=C:/tmp/myapp.zip
handstack extract --file=C:/tmp/myapp.zip --directory=C:/tmp/unzip --options=true
handstack contractpack --directory=C:/projects/myapp/modules/myapp/Contracts --options=true

handstack create --file=C:/tmp/template.zip --directory=C:/tmp/newapp --find=handstack --replace=myapp
handstack replacetext --file=C:/tmp/appsettings.json --find=localhost --replace=prod-host

handstack task --file=task.json --value=wwwroot:run
handstack task --file=task.json --value=*:copy

handstack synusage --directory="%HANDSTACK_HOME%/modules/wwwroot/wwwroot/view" --value=uicontrols > result.csv
handstack publickey --file="C:/projects/MyLib/bin/Release/net10.0/MyLib.dll"
```

## task 명령 참고

- 기본 입력 파일: `handstack/task.json`
- `--value` 형식:
  - 단일/다중: `module:task;module:task`
  - 전체 모듈: `*:task`
- `basepath`와 `commands`에서 `${NAME}` 형식으로 환경 변수를 쓸 수 있습니다. 예) `${HANDSTACK_SRC}/2.Modules/dbclient`. 값이 없는 변수가 있으면 해당 작업을 실행하지 않고 종료 코드 1로 끝납니다. 기본 `task.json`은 `HANDSTACK_SRC`(`env`/`install` 스크립트가 설정)를 사용합니다.
- 환경 변수 이름이 `$`로 시작하는 항목(`$DATE_STRING` 등)은 같은 이름의 토큰을 명령에서 값으로 치환합니다. 여러 항목이 있어도 모두 치환하고 같은 키가 여러 작업에 나와도 오류가 나지 않습니다. `$DATE_STRING`의 값은 날짜 서식(기본 `yyyy-MM-dd`)입니다.
- 작업이 여러 개이면 앞 작업이 실패(`ignoreExit`이 `true`가 아닌 상태에서 명령 종료 코드가 0이 아님)한 시점에 멈추고 종료 코드 1을 반환합니다.

## 종료 코드와 작업 디렉터리

- 명령이 성공하면 0, 예외가 나거나 필수 파일·디렉터리 같은 인자가 잘못되면 1을 반환합니다. 설치 스크립트(`install.ps1`의 `$LASTEXITCODE`, `install.sh`의 `set -e`)가 이 값으로 실패를 감지합니다.
- 상대 경로 인자는 `handstack`을 실행한 현재 디렉터리를 기준으로 해석합니다(실행 파일 위치 `tools/handstack`이 아닙니다). 로그(`appsettings.json`의 `../log/app.log`)는 계속 실행 파일 위치 기준입니다.
- `replacetext`, `create`의 치환 문자열은 정규식이 아니라 문자 그대로 비교합니다. 치환 규칙이 없으면 종료 코드 1입니다.

## 주의사항

- `stop`은 `--pid`, `--port`, `--all` 중 하나를 반드시 지정해야 하며 인자가 없으면 아무것도 종료하지 않고 종료 코드 1을 반환합니다.
- `stop`의 대상은 `ack` 프로세스(`ack`, `dotnet ack.dll`)로 한정됩니다. `--pid`/`--port`가 가리키는 프로세스가 `ack`가 아니면 종료하지 않고 종료 코드 1을 반환하며, 실행 중인 프로세스가 없으면 안내만 하고 0을 반환합니다. `--all`은 이 PC의 모든 `ack`를 종료하므로 운영 환경에서 주의하세요(`dotnet`의 다른 프로세스는 종료하지 않습니다). IPv6 수신(`[::]:8421`)도 포트로 찾습니다.
- `purgecontracts`는 대상 파일을 삭제하는 명령이므로 실행 전 경로를 반드시 검증하세요.
