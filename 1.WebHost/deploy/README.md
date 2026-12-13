# handstack-deploy

`handstack-deploy`는 `publish-package`가 만든 `deploy-<yyyy.MM.rollingno>.zip` 패키지를 저장하고, updater/updater가 읽는 공개 manifest를 제공하는 관리 호스트입니다.

## 자동 업데이트 API

| Method | Path | 인증 | 설명 |
| --- | --- | --- | --- |
| `GET` | `/release/manifest.json` | 없음 | updater가 읽는 최신 업데이트 manifest입니다. |
| `GET` | `/release/packages/{fileName}` | 없음 | 실제 ZIP 다운로드 경로입니다. |
| `POST` | `/api/update-packages` | 관리 키 | `publish-package` ZIP을 업로드하고 카탈로그에 등록합니다. 관리 키가 설정되지 않았으면 `401`입니다. |
| `GET` | `/api/update-packages` | 없음 | 등록된 업데이트 ZIP 목록을 반환합니다. |
| `POST` | `/deploy-error` | 없음 | updater 실패 로그를 저장합니다. |

## manifest 형식

공개 manifest 예:

```json
{
  "version": "2026.05.001",
  "releaseDate": "2026-04-02T09:00:00Z",
  "packageUri": "http://localhost:8520/release/packages/deploy-2026.05.001.zip",
  "packageSha256": "a1b2c3...",
  "packageSize": 25478123,
  "packageSignature": "MEUCIQ...",
  "mandatory": false,
  "maintenanceMode": false,
  "releaseNotes": "",
  "packages": [
    {
      "version": "2026.04.002",
      "releaseDate": "2026-04-02T09:00:00Z",
      "packageUri": "http://localhost:8520/release/packages/deploy-2026.04.002.zip",
      "packageSha256": "....",
      "packageSize": 1024,
      "packageSignature": "MEYCIQ...",
      "releaseNotes": ""
    }
  ]
}
```

- `version`: 서버 최신 버전
- `packages`: 클라이언트가 현재 버전보다 높은 항목만 골라 순차 적용할 패키지 목록
- `packageSignature`: 서버가 `버전 + SHA-256 + 크기`에 만든 ECDSA 서명(Base64)
- `maintenanceMode`: 표시용 값입니다. updater의 검증에는 영향을 주지 않습니다.

## 패키지 서명

updater는 서명이 맞는 패키지만 설치합니다.

- `SigningKeyPath`를 비워 두면(기본) 첫 기동 때 `StorageRoot/keys/`에 `update-private-key.pem`, `update-public-key.pem`(ECDSA P-256)을 만듭니다. 이미 있으면 그대로 씁니다.
- `SigningKeyPath`를 지정하면 자동으로 만들지 않습니다. 그 파일이 없거나 읽을 수 없으면 manifest를 서명 없이 제공하고 시작 시 경고합니다. 암호를 건 PEM은 지원하지 않습니다.
- 지정한 경로에 키를 만들려면 `dotnet deploy.dll --generate-signing-key --Deploy:SigningKeyPath=/secure/update-private-key.pem`을 실행합니다. 기존 파일은 덮어쓰지 않습니다.
- 공개 키 `update-public-key.pem`을 각 설치의 `tools/updater/` 폴더에 복사합니다. 경로는 시작 로그에 남습니다.
- 개인 키는 `PublicRootPath` 아래에 둘 수 없습니다. 파일 권한과 백업을 관리하세요. 키를 잃어 새로 만들면 모든 설치의 공개 키를 다시 복사해야 합니다.

서명은 전송 중 변조와 가짜 manifest를 막습니다. 관리 키를 가진 사람이 올린 패키지는 서버가 서명하므로 관리 키를 서명 키만큼 엄격하게 관리하세요.

## 설정

`appsettings.json`의 `Deploy` 섹션:

- `ServiceName`: 서비스 표시 이름
- `ManagementHeaderName`: 관리 API 키 헤더명, 기본 `X-Deploy-Key`
- `ManagementKey`: 업로드 API 보호용 키. 비워 두면(기본) 업로드를 모두 거부합니다. 값을 넣을 때는 16자 이상이어야 하며, 짧거나 `CHANGE-THIS`가 들어 있으면 기동에 실패합니다.
- `SigningKeyPath`: 서명 개인 키 PEM 경로. 상대 경로는 실행 디렉터리 기준입니다.
- `StorageRoot`: 패키지, 카탈로그, 오류 로그 저장 루트. 비워 두면(기본) `$HANDSTACK_HOME/deploy`를 쓰고, `HANDSTACK_HOME`도 없으면 실행 디렉터리 하위 `storage`를 쓰되 시작 시 경고합니다. 상대 경로는 실행 디렉터리 기준이며, 실행 디렉터리 하위는 재빌드(PreBuild `RemoveDir`)나 컨테이너 재생성 때 지워질 수 있습니다. Docker 이미지는 `Deploy__StorageRoot=/data/deploy`와 볼륨으로 이 경로를 분리합니다.
- `DefaultChannel`, `DefaultPlatform`: 예약 설정 항목, 현재 코드에서 참조되지 않음
- `PublicRootPath`: 공개 정적 파일 루트. 비우면 `StorageRoot/public`이며, 상대 경로면 실행 디렉터리 기준
- `PublicRequestPath`: 공개 패키지 경로 prefix, 기본 `release`
- `Mandatory`: 강제 업데이트 여부
- `MaintenanceMode`: 점검 모드 표시 값
- `ReleaseNotes`: 최신 manifest 기본 릴리스 노트

패키지는 `PublicRootPath/packages`, 카탈로그는 `StorageRoot/update-catalog.json`, 오류 보고는 `StorageRoot/errors` 아래에 저장됩니다.

기존 `bin/.../storage`(실행 디렉터리 하위)에 패키지가 있다면 새 `StorageRoot`로 `packages`, `update-catalog.json`을 직접 복사해야 합니다. 자동 이전은 하지 않습니다.

업로드는 임시 파일에 쓰고 SHA-256을 계산한 뒤 `File.Move`로 교체하며 카탈로그도 같은 방식으로 저장합니다. 같은 숫자 버전(`2026.04.001`과 `2026.04.1`)은 같은 항목으로 보고 교체하며, 파일 이름이 다르면 이전 ZIP을 지웁니다. 업로드 한도는 요청 본문과 multipart 모두 1GB입니다.

`GET /api/update-packages`는 camelCase(`success`, `items[].version`, `fileName`, `size`, `releaseDate`, `releaseNotes`)로 응답합니다. 관리 화면(`/`)은 값을 `textContent`로만 렌더링합니다.

## 업로드 예시

관리 키는 서버와 업로드하는 쪽에 같은 값을 줍니다.

```powershell
$env:Deploy__ManagementKey = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
Invoke-RestMethod `
  -Method Post `
  -Uri http://localhost:8520/api/update-packages `
  -Headers @{ 'X-Deploy-Key' = $env:Deploy__ManagementKey } `
  -Form @{
      file = Get-Item .\packages\deploy-2026.05.001.zip
      releaseNotes = 'May rollout'
      releaseDate = '2026-05-01T09:00:00Z'
  }
```

## 로컬 실행

```powershell
dotnet run --project 1.WebHost/deploy/deploy.csproj
```

기본 주소(`appsettings.json`의 `Urls`, `ASPNETCORE_URLS`가 있으면 그 값이 우선):

```text
http://localhost:8520
```
