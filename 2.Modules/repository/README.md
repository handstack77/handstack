# repository 모듈

## 개요
`repository`는 파일 저장소 추상화 모듈입니다. 파일 업로드/다운로드뿐 아니라 메타데이터 저장, 의존 ID 변경, 파일명 변경, 가상 경로 다운로드, 썸네일 생성까지 담당합니다.

## 책임 범위
- 저장소 선언 JSON을 읽어 업로드/다운로드 정책을 적용합니다.
- 로컬 파일 시스템과 클라우드 스토리지를 공통 인터페이스로 노출합니다.
- 파일 메타데이터를 거래 계약이나 모듈 내부 SQL 실행으로 관리합니다.
- MediatR 요청으로 들어온 저장소 작업을 처리합니다.
- 저장소 계약 파일 변경을 감시해 런타임 캐시를 갱신합니다.

## 주요 진입점
- `GET /repository/api/storage/refresh`
- `GET /repository/api/storage/action-handler`
- `GET /repository/api/storage/get-repository`
- `POST /repository/api/storage/upload-file`
- `POST /repository/api/storage/upload-files`
- `POST /repository/api/storage/download-file`
- `GET /repository/api/storage/http-download-file`
- `GET /repository/api/storage/virtual-download-file`
- `GET`, `DELETE /repository/api/storage/virtual-delete-file`
- `GET /repository/api/storage/remove-item`
- `GET /repository/api/storage/remove-items`
- 주요 구현 클래스
  - `StorageController`
  - `StorageProviderFactory`
  - `RepositoryRequestHandler`
  - `StorageRefreshRequestHandler`

## 주요 디렉터리
- `Areas/repository/Controllers/StorageController.cs`: 업로드/다운로드/삭제/조회 API
- `Extensions`: 저장소 공급자, 저장소 경로 계산, 모듈 API 클라이언트
- `Services/StorageProviderFactory.cs`: 저장소 구현 선택
- `Contracts/repository`: 저장소 선언 JSON
- `Contracts/dbclient`, `Contracts/transact`: 메타데이터 저장/조회용 보조 계약

## 계약 및 데이터 자산
- `Contracts/repository/*.json`이 저장소 선언 계약입니다.
- `DatabaseContractPath`로 연결된 `dbclient` 계약이 파일 메타데이터 테이블을 관리합니다.
- `Contracts/transact`는 저장소 메타데이터 조작을 일반 거래처럼 호출할 수 있게 해 줍니다.
- 지원 저장소 타입은 `FileSystem`, `AzureBlob`, `AwsS3`, `GoogleCloudStorage`입니다. 이전 문서의 `AWS_S3`로 등록한 저장소도 `AwsS3`와 같은 타입으로 처리합니다.

## 설정 포인트
- `FileServerUrl`: 외부 다운로드 기본 URL
- `ContractBasePath`: 저장소 선언 계약 루트
- `DatabaseContractPath`: 메타데이터 SQL 계약 루트
- `XFrameOptions`, `ContentSecurityPolicy`: 프레임 임베드/보안 정책
- `MaxImagePixels`: `UploadTypeID`가 `Profile`이고 `UploadOptions`로 썸네일·리사이즈를 지정한 업로드에서 디코딩 전에 확인하는 이미지 해상도(가로×세로 픽셀) 상한입니다. 기본값 `50000000`이며 초과하면 업로드를 거부하고 `0` 이하이면 제한하지 않습니다.
- `AzureBlobPublicAccess`: `AzureBlob` 저장소 컨테이너를 새로 만들 때 익명 읽기(`Blob`)로 만들지 정합니다. 기본값 `false`(비공개)이며 이미 있는 컨테이너의 접근 수준은 바꾸지 않습니다. 비공개 컨테이너는 `IsVirtualPath`의 직접 URL이 익명으로 열리지 않으므로 `http-download-file` 경로로 내려받습니다.
- `ModuleLogFilePath`: 저장소 모듈 로그 위치

## 실행 흐름
1. 클라이언트는 `repositoryID`와 `dependencyID`를 기준으로 업로드/다운로드를 요청합니다.
2. `StorageController`는 저장소 정의 JSON에서 정책과 저장소 타입을 찾습니다.
3. `StorageProviderFactory`가 실제 저장소 구현체를 선택해 바이너리를 저장합니다.
4. 파일 메타데이터는 `dbclient`/`transact` 계약 또는 모듈 내부 SQL 실행으로 기록됩니다.

## 운영 메모
- `IsContractFileWatching=true`이면 저장소 정의 JSON 수정이 런타임에 반영됩니다.
- 로컬 파일 저장과 클라우드 저장을 같은 API 표면으로 노출할 수 있습니다.
- SkiaSharp를 사용하므로 이미지 처리 네이티브 라이브러리 배포가 필요합니다.
- 본문을 그대로 보내는 `upload-file`(`X-File-Name`/`X-File-Size` 헤더)은 `X-File-Size`를 참고용으로만 보고, 실제로 읽은 바이트 수로 `UploadSizeLimit`을 판단하고 저장 크기를 기록합니다. 헤더 크기와 무관하게 한도를 넘으면 거부합니다.
- 파일 저장은 항상 기존 파일을 비우고 새로 씁니다. 같은 이름으로 짧은 파일을 덮어써도 이전 파일의 뒷부분이 남지 않습니다.
- 업로드 건수(`UploadCount`)는 이미 등록된 건수와 새로 올리는 건수의 합이 한도를 넘으면 거부합니다. `upload-file`은 이미 한도만큼 있으면 거부하고, `upload-files`는 기존 건수가 있어도 합계가 한도 이하이면 허용하며 기존 건수가 없어도 한 번에 한도를 넘는 건수를 올리면 거부합니다.
- `IsAutoPath` 폴더 이름(`yyyy`, `yyyy-MM`, `yyyy-MM-dd`)과 항목에 저장하는 `PolicyPath`는 같은 형식입니다. 업로드 한 번에 쓰는 폴더·`PolicyPath`·상대 경로는 같은 시각으로 계산하고, 삭제·이름 변경·클라우드 다운로드는 현재 시각이 아니라 항목에 저장된 `PolicyPath`로 폴더를 찾으므로 월·일 경계를 넘어도 같은 폴더를 가리킵니다. 이전 버전이 저장한 `yyyyMM`/`yyyyMMdd` 값(`PolicyPath`)도 읽을 때 같은 폴더 이름으로 해석합니다.

## 접근 제어

`AccessMethod`는 `download-file`(POST), `http-download-file`, `virtual-download-file`, 가상 경로(`/repository/{ApplicationID}/{RepositoryID}/...`)에 같은 기준으로 적용합니다.

| 값 | 허용 조건 |
|---|---|
| `public` | 제한 없음 |
| `protected` | `Referer`의 호스트·포트가 요청을 받은 주소와 같거나, `Referer`의 스킴·호스트·포트가 `WithOrigins` 항목과 일치. 가상 경로는 같은 PC의 직접 요청(프록시 헤더 없음)도 허용 |
| `private` | 로그인: 인증 티켓, `{CookiePrefixName}.BearerToken` 쿠키, 또는 `BearerToken` 이름의 쿠키·헤더·쿼리. 토큰은 같은 `HostAccessID`로 발급했고 `VerifyTokenID`가 맞고 만료 전이어야 함 |

- 거부하면 다운로드 API는 400, 가상 경로는 본문 없는 404를 돌려줍니다.
- `protected`는 인증이 아닙니다. `Referer`는 브라우저 밖에서 꾸밀 수 있으므로 다른 사이트의 링크를 막는 용도로만 쓰고, 기밀 파일은 `private`을 사용합니다.
- `private`은 로그인 여부만 확인합니다. 파일 소유자나 업무 권한은 확인하지 않습니다.
- `Referrer-Policy: no-referrer` 화면에서는 `protected` 파일을 받을 수 없습니다.
- 리버스 프록시가 `Host`를 바꾸면 화면 주소를 `WithOrigins`에 등록합니다. 같은 PC의 프록시는 `X-Forwarded-For`를 넘겨야 외부 요청이 같은 PC 요청으로 처리되지 않습니다.

## 업로드 파일의 격리

올린 파일의 스크립트가 앱 권한으로 실행되지 않도록, 가상 경로와 다운로드 API의 파일 응답에 `X-Content-Type-Options: nosniff`와 `Content-Security-Policy: sandbox allow-scripts allow-forms allow-popups allow-modals allow-downloads`를 붙입니다. `Content-Type`이 정확히 `application/pdf`이면 브라우저 PDF 보기를 위해 `sandbox`를 붙이지 않습니다.

- HTML·SVG는 화면에 열리고 스크립트도 실행되지만 출처가 분리되어, 앱의 쿠키·`localStorage`에 접근하거나 로그인 상태로 API를 호출할 수 없습니다. 올린 HTML이 그렇게 동작해야 하는 구성은 지원하지 않습니다.
- `<img>` 표시, 내려받기, 가상 경로의 `?ext=`·`?mimeType=` 재정의는 그대로 동작합니다.

## 콜백과 설정 조회

- `upload-files`의 콜백 HTML은 요청 값과 파일 정보를 JavaScript 문자열로 이스케이프합니다. `postMessage`는 요청 화면(`Origin`)의 호스트·포트가 repository 주소와 같거나 `Origin`이 `WithOrigins`에 있으면 그 주소로, 아니면 같은 출처(`/`)로만 보냅니다.
- `get-repositorys`는 `PhysicalPath`, `SettingFilePath`, `BlobConnectionString`, `SQLiteConnectionString`, `GcsCredentialFile`, `AwsAccessKey`, `AwsSecretKey`를 빈 값으로 돌려줍니다. 호출 권한은 확인하지 않으므로 나머지 설정(저장소 ID, 버킷·컨테이너 이름 등)은 계속 조회됩니다.

## 경로와 파일명 보호
- `upload-file`, `upload-files`는 `FileName` 쿼리, multipart 파일 이름, `X-File-Name` 헤더에 경로 구분자(`/`, `\`), `:`, 운영체제가 금지하는 문자, 끝의 점·공백, Windows 예약 이름(`CON`, `PRN`, `AUX`, `NUL`, `COM0~9`, `LPT0~9` 등)이 있으면 모든 OS에서 `Result: false`로 거부합니다. `upload-files`는 하나라도 해당하면 기존 파일을 지우거나 저장하기 전에 요청 전체를 거부합니다. `action-handler`의 `UpdateFileName`도 같은 규칙입니다.
- 로컬 파일 시스템 저장소는 최종 경로가 항목의 저장 폴더 밖이면 쓰지 않고, 메타데이터에 이미 저장 폴더 밖을 가리키는 이름이 있으면 파일 삭제를 건너뛰고 경고를 남깁니다.
- `UploadExtensions`의 `;` 목록에 없는 확장자는 `upload-file`, `upload-files`, 파일명 변경(`UpdateFileName`)에서 거부합니다. 대소문자는 구분하지 않고 `*/*`, `*`, 빈 값은 제한이 없습니다. 원본 파일명과 `FileName` 값을 모두 검사하며, 확장자가 없는 이름(`blob-…` 등)은 허용합니다. 파일 내용(매직 바이트)은 검사하지 않습니다.
- `virtual-delete-file`은 같은 PC 요청, `AuthorizationKey` 헤더, `module.json`의 `AllowClientIP` 중 하나를 만족해야 합니다. `GET`은 브라우저가 `Sec-Fetch-Site: cross-site`로 표시한 요청을 거부합니다. `subDirectory`와 `fileName`의 `..`, 절대 경로는 400으로 거부하고, 삭제에 성공하면 200과 `DeleteResult` JSON을 돌려줍니다.

## 빌드 및 작업 명령
```powershell
.\build.ps1
.\task.ps1
```
