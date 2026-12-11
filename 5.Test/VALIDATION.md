# 테스트 프로젝트 검증 결과

2026-12-11 Windows x64에서 검증했습니다. 보안 경계를 지키는 테스트만 남겨 현재 테스트 프로젝트는 호스트 2개, 모듈 4개로 총 6개입니다. 솔루션 폴더와 실제 디스크 구조는 일치합니다.

## Debug 전체 실행

`./5.Test/Test.ps1`로 프로젝트 6개를 순서대로 빌드·실행해 통과 31개, 실패 0개, 건너뜀 0개를 확인했습니다. 빌드 경고도 없습니다.

| 테스트 프로젝트 | 통과 | 실패 | 건너뜀 |
|---|---|---|---|
| Agent.Tests | 7 | 0 | 0 |
| DbClient.Tests | 10 | 0 | 0 |
| Deploy.Tests | 4 | 0 | 0 |
| Forwarder.Tests | 3 | 0 | 0 |
| GraphClient.Tests | 5 | 0 | 0 |
| Logger.Tests | 2 | 0 | 0 |

## 구조와 참조

`Directory.Build.props`는 `5.Test` 바로 아래에 유지하며 `xunit.v3.mtp-off`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk` 버전을 한 곳에서 관리합니다. 임시 디렉터리 생성·정리는 사용하는 테스트 클래스 내부의 비공개 `TestDirectory`가 담당합니다. `Test.ps1`은 `1.WebHost`, `2.Modules` 아래의 프로젝트를 탐색합니다. 테스트 프로젝트는 배포 목록에 포함하지 않습니다.

## 범위와 제한

외부 DB별 업무·그래프 서버·LLM·클라우드 저장소·운영 배포는 기본 테스트에서 실행하지 않습니다. 보안 경계 밖의 호스트·모듈·인프라에는 단위 테스트가 없으며 빌드와 스모크 테스트로 확인합니다. 프로젝트별 범위는 [README.md](README.md)를 참고합니다.
