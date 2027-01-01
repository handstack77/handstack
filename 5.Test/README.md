# HandStack 테스트

솔루션과 실제 디스크의 `5.Test` 아래를 `1.WebHost`, `2.Modules`로 동일하게 분류합니다. 테스트 프로젝트 이름에는 `HandStack.` 접두어를 사용하지 않습니다. 인증·경로 이탈 거부·SQL 값 바인딩처럼 보안 경계를 지키는 규칙과 C# 함수의 제한 시간·컴파일 규칙을 회귀 테스트로 유지하며, 호스트 3개와 모듈 7개에 대응하는 .NET 10/xUnit 테스트 프로젝트 10개가 있습니다.

현재 실행 결과는 [VALIDATION.md](VALIDATION.md)에 기록합니다.

```text
5.Test/
├─ 1.WebHost/          # Ack.Tests, Agent.Tests, Deploy.Tests
├─ 2.Modules/         # ApiBridge.Tests, DbClient.Tests, Forwarder.Tests, Function.Tests, GraphClient.Tests, Logger.Tests, Transact.Tests
├─ Directory.Build.props
├─ Test.ps1
├─ README.md
└─ VALIDATION.md
```

## 실행

저장소 루트에서 실행합니다. 원본 프로젝트의 PostBuild는 실행 결과와 계약을 복사하므로 전체 실행에는 격리 경로를 설정하는 스크립트를 사용합니다.

```powershell
# 모든 테스트 프로젝트를 순서대로 빌드·실행합니다.
./5.Test/Test.ps1

# 특정 프로젝트의 회귀 테스트를 실행합니다.
./5.Test/Test.ps1 -Project DbClient.Tests

# 테스트 메서드 조건을 추가합니다.
./5.Test/Test.ps1 -Project DbClient.Tests -Filter 'FullyQualifiedName~SqlFilterTests'

# Release 구성으로 실행합니다.
./5.Test/Test.ps1 -Configuration Release

# 개별 프로젝트도 직접 실행할 수 있습니다.
dotnet test 5.Test/2.Modules/Forwarder.Tests/Forwarder.Tests.csproj
```

스크립트는 임시 `HANDSTACK_HOME`과 `RdyWwwrootOutputDir`을 생성하고 기존 환경 변수를 복원합니다. 끝에 프로젝트별 결과와 TRX 저장 경로를 표시하며 빌드·테스트 실패나 결과 파일 누락이 있으면 종료 코드 1을 반환합니다. 결과는 임시 디렉터리에 남깁니다.

`Directory.Build.props`는 공통 패키지, 비배포 설정과 ProjectReference의 격리 출력 기본값을 관리합니다. 개별 프로젝트를 직접 실행해도 참조 프로젝트의 PostBuild는 기본적으로 임시 `handstack-tests/<테스트 프로젝트>` 아래에 복사합니다. 사용자 지정 격리 경로는 `HANDSTACK_TEST_HOME`으로 설정할 수 있습니다. 테스트는 `build.*`의 실행 프로젝트 목록과 `publish.*` 배포 목록에 추가하지 않습니다.

테스트 패키지는 `xunit.v3.mtp-off`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` 조합이며 버전은 `5.Test/Directory.Build.props` 한 곳에서만 지정합니다. `xunit.v3` 4.x는 기본이 Microsoft Testing Platform이라 .NET 10 SDK에서 VSTest 방식 `dotnet test`가 오류로 거부되므로, MTP를 끈 `mtp-off` 변형으로 `Test.ps1`의 `--filter`·TRX 로거 흐름을 유지합니다.

## 자동 실행

`master` 대상 PR과 `master` 푸시마다 [`.github/workflows/ci.yml`](../.github/workflows/ci.yml)이 `build.ps1`(Windows)과 `Test.ps1`(Windows, Ubuntu)을 실행합니다. 프로젝트별 통과·실패 수는 실행 요약에 표시하고 TRX는 아티팩트로 14일간 보관합니다. `WindowsMachineGuidIsUsedWithDefaultProviders`는 Windows가 아니면 검증 없이 통과하므로 Windows 결과로 확인합니다.

## 프로젝트별 기본 회귀 범위

| 원본 | 테스트 프로젝트 | 검증 범위 |
|---|---|---|
| `1.WebHost/ack` | [Ack.Tests](1.WebHost/Ack.Tests/Ack.Tests.csproj) | 관리 키(HostAccessID) 유도, 기본값·빈 값·머신 ID 읽기 실패에서 공개 상수 해시 거부, 모듈 직접 호출 접근 판정(`ModuleAuthorization`: 같은 PC·프록시 헤더·키·IP 목록·와일드카드·유도 키) |
| `1.WebHost/agent` | [Agent.Tests](1.WebHost/Agent.Tests/Agent.Tests.csproj) | 관리 키 인증 거부·공백 처리·헤더 설정, ack 관리 키 유도(머신 ID·호스트명 폴백), 약한 관리·브리지 키 거부, 비밀번호 해시와 평문 계정 로그인 |
| `1.WebHost/deploy` | [Deploy.Tests](1.WebHost/Deploy.Tests/Deploy.Tests.csproj) | 패키지 설치 경로 허용 목록·상위 경로 이탈 거부, 업데이트 버전 비교(2~4자리), 키 미설정 시 업로드 거부, 약한 관리 키 거부, 패키지 서명과 서명 키 생성 조건 |
| `2.Modules/apibridge` | [ApiBridge.Tests](2.Modules/ApiBridge.Tests/ApiBridge.Tests.csproj) | 직접 중개 경로 허용 목록·`/admin`·`/health`·`..`·인코딩 우회 거부, 민감 요청 헤더·`Set-Cookie` 제거, 서버 정의 검증, `.abr` 절대 URL·예약 경로 거부, 템플릿 URL 인코딩·JSON 이스케이프, 응답 매핑, 상태 응답에 `AdminToken` 미포함 |
| `2.Modules/dbclient` | [DbClient.Tests](2.Modules/DbClient.Tests/DbClient.Tests.csproj) | SQL 필터 값 바인딩·미등록 필터 거부, `#{}`·`${}` 치환의 중첩 자리표시자·MySQL 역슬래시 우회 차단, 런타임 데이터 원본 추가의 복호화 반영·만료 없음·복호화 실패 거부, `AllowClientIP` 기본값이 비어 있고 `IsAllowAuthorization`이 공용 판정을 따르는지 |
| `2.Modules/forwarder` | [Forwarder.Tests](2.Modules/Forwarder.Tests/Forwarder.Tests.csproj) | IP 허용 목록·BearerToken 누락 거부 |
| `2.Modules/function` | [Function.Tests](2.Modules/Function.Tests/Function.Tests.csproj) | C# 함수의 동기·비동기 제한 시간 응답, 시간 초과 뒤 끝난 실행의 로그, 예외 메시지 유지, 동시 첫 호출의 1회 컴파일, 컴파일 실패 재시도, 컴파일 중 캐시 무효화 |
| `2.Modules/logger` | [Logger.Tests](2.Modules/Logger.Tests/Logger.Tests.csproj) | 로그 SQL 매개변수화·필수 값 검증, 목록 조회 기간 기본값·날짜 형식 보정 |
| `2.Modules/transact` | [Transact.Tests](2.Modules/Transact.Tests/Transact.Tests.csproj) | 거래·워크플로 컨트롤러의 계약 권한 판정(`Roles`·`Policys`·`TransactionTokens`): 지정한 조건이 맞지 않는 로그인 사용자 거부, 맞는 사용자 허용 |

logger와 function의 내부 규칙은 각각 `Logger.Tests`, `Function.Tests` 어셈블리에만 `InternalsVisibleTo`로 공개합니다. 업무 API의 공개 범위는 바뀌지 않습니다. 임시 파일이 필요한 테스트 클래스는 자체 비공개 `TestDirectory`를 포함하며, 테스트 전용 경로를 확인한 뒤 정리합니다.

## 환경 의존 통합 검증

일반 테스트에는 외부 DB, 그래프 서버, 실제 LLM, 클라우드 저장소, 프로세스 시작·중지와 배포 적용을 연결하지 않습니다. 각 환경이 준비된 경우 해당 기능의 통합 검증을 추가합니다. SQLite와 파일 감시 테스트는 테스트가 소유한 로컬 데이터만 사용합니다.
