# forwarder 모듈

## 개요
`forwarder`는 `requestKey` 기반 화이트리스트 포워드 프록시 모듈입니다. 등록된 대상 URL로 서버 사이드 HTTP 요청을 전달하고, 상위 프록시, HTTPS 예외, 타임아웃, 리다이렉트 정책을 모듈 설정에서 제어합니다.

## 책임 범위
- 요청 키(`requestKey`) 기반 화이트리스트 프록시를 제공합니다.
- 허용된 대상 URL에 대해서만 HTTP 요청을 전달합니다.
- HTML 응답에 `<base>` 태그를 주입해 상대 경로 리소스가 원본 기준으로 동작하게 만듭니다.
- 상위 프록시와 HTTPS 예외, 타임아웃, 리다이렉트 정책을 한곳에서 제어합니다.

## 주요 진입점
- `GET /forwarder/api/proxy/get-client-ip`
- `* /forwarder/api/proxy/pipe?requestKey=...`
- `GET /forwarder/api/forward-proxy-lab/*`
- 주요 구현 클래스
  - `ProxyController`
  - `ForwardProxyService`
  - `ForwardProxyLabController`

## 주요 디렉터리
- `Areas/forwarder/Controllers/ProxyController.cs`: 프록시 엔드포인트
- `Areas/forwarder/Controllers/ForwardProxyLabController.cs`: 실험용 대상 페이지와 응답
- `Services/ForwardProxyService.cs`: `HttpClient` 기반 프록시 실행 핵심
- `Models`, `Entity`: 요청/응답 및 설정 모델

## 계약 및 데이터 자산
- 직접 사용하는 거래 계약이나 SQL 계약은 없습니다.
- `ForwardUrls` 설정이 이 모듈의 실행 계약 역할을 합니다.

## 설정 포인트
- `ForwardUrls`: `requestKey -> targetUrl`을 담는 단일 JSON 객체 화이트리스트
- `AuthorizationKey`: `pipe` 접근 판정에 쓰지 않습니다.
- `UseProxy`, `ProxyServer`, `ProxyUsername`, `ProxyPassword`, `ProxyBypass`: 상위 프록시 체인 설정
- `IgnoreHTTPSErrors`: 테스트 환경 TLS 예외 허용 여부
- `AutomaticDecompression`: 대상 응답의 압축 처리 방식(기본 `false`). `false`면 압축을 해제하지 않고 `Accept-Encoding`과 `Content-Encoding`을 그대로 통과시킵니다. `true`면 `gzip`/`deflate`/`br` 응답을 프록시가 해제해 비압축으로 전달하고 클라이언트의 `Accept-Encoding`은 대상에 전달하지 않습니다.
- `RequestTimeoutMS`, `MaxRedirects`: 응답 시간과 리다이렉트 제어
- `AllowClientIP`: 호출 허용 IP 목록
- `ForwardCookies`: `requestKey`별로 대상에 보낼 HandStack 쿠키 이름
- `LabContentSecurityPolicy`: Lab 응답의 CSP 헤더 사용 여부(기본 `true`)

## 실행 흐름
1. 클라이언트는 `requestKey`를 전달합니다. BearerToken은 선택 사항이며, 전달된 경우에만 검증해 로그에 남길 사용자 정보로 사용합니다(검증에 실패해도 요청 자체는 차단하지 않습니다).
2. `ProxyController`가 호출자 IP가 `AllowClientIP`에 해당하는지 확인한 뒤 `ForwardUrls`에서 `requestKey`에 해당하는 대상 URL을 찾습니다.
3. `ForwardProxyService`가 `HttpClient`로 대상 URL에 요청을 전달합니다.
4. HTML 응답이면 `ProxyController`가 `<base>` 태그를 주입한 뒤 응답을 반환합니다. 압축 응답이 그대로 통과되는 경우(`AutomaticDecompression=false`이고 `Content-Encoding` 존재)에는 본문을 바꾸지 않으므로 `<base>`를 주입하지 않습니다. 압축된 HTML에도 `<base>`가 필요하면 `AutomaticDecompression=true`로 설정합니다.

## 운영 메모
- `ForwardUrls`에 등록된 키만 프록시할 수 있으며, `AllowClientIP`에 허용된 요청만 프록시할 수 있습니다.
- BearerToken 검증 실패는 요청을 차단하지 않으며, `AllowClientIP`와 `requestKey` 화이트리스트가 실제 접근 통제 기준입니다.
- 브라우저 쿠키, localStorage, IndexedDB를 서버에서 저장하거나 복원하지 않습니다.
- `UseProxy`를 켠 경우 `ProxyServer`가 비어 있으면 모듈 초기화 중 오류가 발생합니다.
- `IgnoreHTTPSErrors`는 테스트 환경에서만 사용하고 운영에서는 대상 인증서 문제를 먼저 해결하는 것이 안전합니다.

### 기본 샘플 키
- `sample-api`
- `lab-html`
- `lab-json`
- `lab-echo`
- `lab-redirect`
- `lab-cookie-set`
- `lab-cookie-read`
- `lab-slow`

## 접근 통제와 쿠키

- `pipe`와 `forward-proxy-lab/proxy-execute`는 `AllowClientIP`에 없는 호출을 403으로 거부합니다. `AuthorizationKey`는 판정에 쓰지 않습니다. 설정 항목은 남아 있지만 키를 보내도 통과하지 않습니다.
- 기본값은 `["*"]`(모든 IP 허용)이며, 빈 목록도 `*`로 처리합니다.
- 같은 PC에서 직접 부르는 호출은 `127.0.0.1`, `::1`, `localhost` 중 하나를 적으면 허용합니다. `X-Forwarded-For` 같은 프록시 헤더가 있으면 같은 PC로 보지 않습니다. 같은 PC의 리버스 프록시가 프록시 헤더를 붙이지 않으면 외부 요청도 이 항목으로 통과합니다.
- 대상에 보내는 요청에서 HandStack 쿠키를 뺍니다. 이름이 `<CookiePrefixName>.`(기본 `HandStack.`)이나 `.AspNetCore.`로 시작하는 쿠키, 세션 쿠키, `X-CSRF-TOKEN`입니다. 다른 쿠키는 그대로 전달합니다.
- 특정 대상에 보내야 하면 `ForwardCookies`에 `requestKey`별 쿠키 이름을 적습니다. 예: `"ForwardCookies": { "internal-api": ["HandStack.Member"] }`
- 대상 응답의 `Set-Cookie` 중 위 이름의 쿠키는 `ForwardCookies`와 상관없이 버립니다.
- 쿠키 제거는 서버가 대상에 보내는 헤더에만 적용됩니다. `pipe`로 중계한 HTML은 HandStack 주소에서 열리므로 그 페이지의 스크립트는 브라우저에서 `HttpOnly`가 아닌 쿠키를 읽을 수 있습니다. 신뢰하지 않는 대상은 `ForwardUrls`에 등록하지 마세요.

## Lab

- `proxy-execute`는 요청의 `Host`가 루프백이면 서버가 받은 포트와 같을 때, 그 밖에는 `AppSettings:WithOrigins`에 있을 때만 그 주소의 `pipe`를 호출합니다. 리다이렉트를 따라가지 않고, 호출 사이에 쿠키를 저장하지 않습니다.
- `proxy-execute`가 다시 `pipe`를 부르므로 `AllowClientIP`를 좁히면 서버 자신의 호출(`localhost` 등)도 허용해야 합니다.
- `LabContentSecurityPolicy`(기본 `true`)는 Lab의 HTML·SVG 응답에 `script-src 'self' 'unsafe-inline'; object-src 'none'`을 추가합니다. `false`면 추가하지 않습니다.
- 이 정책은 다른 주소의 스크립트만 막습니다. Lab 페이지는 요청 값을 인코딩 없이 넣으므로 인라인 스크립트 삽입(반사형 XSS)은 막지 못합니다. 운영에서는 Lab 경로를 노출하지 마세요.

## 빌드 및 작업 명령
- 저장소 공통 `build.ps1`/`build.bat`/`build.sh`에 포함됩니다. 모듈만 빌드하려면 프로젝트를 직접 지정합니다.
```powershell
dotnet build 2.Modules\forwarder\forwarder.csproj
```
- 모듈 단위 게시는 `2.Modules\forwarder\publish.bat`를 사용합니다.
```cmd
2.Modules\forwarder\publish.bat win build Debug x64
```
