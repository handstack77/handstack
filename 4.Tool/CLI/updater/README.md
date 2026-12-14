# updater CLI

`updater`는 HandStack 시작 시 현재 설치 버전과 서버 manifest를 비교하고, 필요하면 현재 프로세스에서 직접 패키지를 적용한 뒤 `ack`를 올리는 진입점입니다.

`ack` 자체에는 업데이트 전용 HTTP 엔드포인트를 두지 않고, 업데이트 책임은 updater에만 둡니다.

## 역할

- `app/version.json` 확인 및 없으면 자동 생성
- `/release/manifest.json` 조회
- downgrade 방지(버전은 `major.minor[.build[.revision]]` 2~4자리 숫자 비교이며 `2026.12.2.10`이 `2026.12.2.9`보다 높습니다)
- 현재 버전보다 높은 패키지를 순차 적용 대상으로 계산
- 업데이트 필요 시 패키지 서명 검증/다운로드/해시 검증/적용/마이그레이션 직접 수행
- 업데이트 불필요 시 적용 단계를 건너뛰고 종료 코드 0으로 끝납니다. 이 경우 updater는 `ack`를 기동하지 않습니다.

## 실행 예시

```powershell
dotnet run --project 4.Tool/CLI/updater/updater.csproj -- `
  --manifest-url=http://localhost:8520/release/manifest.json `
  --error-url=http://localhost:8520/deploy-error
```

## 옵션

- `--manifest-url`: 공개 manifest 주소. 미지정 시 `appsettings.json`의 `HandstackUpdateManifestUrl`
- `--error-url`: 실패 보고 주소. 미지정 시 `appsettings.json`의 `HandstackUpdateErrorUrl`
- `--install-root`: HandStack 설치 루트. 기본값은 `tools/updater` 기준 상위 2단계
- `--ack-path`: ack 실행 파일 경로. 기본값은 `app/ack(.exe)`
- `--initial-version`: `version.json`이 없을 때 기록할 기본 버전. 기본값 `1.0.0`
- `--ack-process-id`: Mandatory 업데이트 시 강제 종료할 ack 프로세스 ID. 값이 없으면 종료 단계를 건너뜁니다.

## 패키지 서명 검증

- updater 실행 폴더(`tools/updater/`)에 [deploy](../../../1.WebHost/deploy/README.md)의 공개 키 `update-public-key.pem`이 있어야 합니다. 없으면 모든 업데이트를 거부합니다.
- 적용할 패키지마다 `packageSignature`(`버전 + SHA-256 + 크기`의 ECDSA 서명)를 확인한 뒤 내려받고, 내려받은 파일의 크기와 SHA-256을 다시 확인합니다. manifest의 `maintenanceMode`는 검증에 영향을 주지 않습니다.
- `version.json`에는 manifest 상단의 `version`이 아니라 적용한 서명 패키지 중 가장 높은 버전을 기록합니다.
- 패키지 안의 `update-public-key.pem`은 복사하거나 삭제하지 않습니다.
- `handstack-secrets.json`은 서버마다 관리하는 파일이므로 패키지에 들어 있거나 삭제 항목이어도 덮어쓰거나 삭제하지 않습니다.
- `http://`와 `https://`를 모두 받습니다. `http://`에서는 실패 로그가 평문으로 전송됩니다.
- 로컬 manifest 파일로 업데이트할 때도 `deploy`가 만든 서명이 필요합니다.

서명 검증이 없던 updater를 쓰는 설치는 `tools/updater/` 폴더를 새 버전으로 직접 교체하고 공개 키를 넣어야 합니다. Windows에서는 실행 중인 updater가 자기 파일을 덮어쓸 수 없어, 업데이트 패키지에 `tools/updater`가 들어 있으면 업데이트가 실패합니다. 패키지를 만들 때 `--exclude=tools/updater/**`로 제외하세요.

## 설정 파일

`updater/appsettings.json`

```json
{
  "HandstackUpdateManifestUrl": "http://localhost:8520/release/manifest.json",
  "HandstackUpdateErrorUrl": "http://localhost:8520/deploy-error"
}
```

## 실행 원칙

- 사용자는 `ack` 대신 `updater`를 진입점으로 실행합니다.
- 업데이트가 필요하면 updater가 잠금/검증/적용을 직접 수행합니다.
- 업데이트 적용이 성공하면 updater가 최종적으로 `ack`를 올립니다.
- 업데이트 적용이 실패하면(공개 키 없음, 서명·해시 불일치 포함) `ack`를 기동하지 않고 종료 코드 1로 종료합니다. 이미 실행 중인 `ack`는 건드리지 않습니다.
- manifest 조회 실패, 적용할 패키지 없음, 서버 버전이 현재보다 낮음처럼 적용을 건너뛰는 경로는 종료 코드 0입니다.

## 패키지 캐시와 정리

- 내려받은 패키지는 `staging/package-cache/downloads/<버전>/`, 압축 해제본은 `staging/package-cache/extracted/<버전>/`에 둡니다. 해제가 끝나면 `extracted/<버전>.extracted.json`에 패키지 SHA-256을 기록합니다.
- 같은 버전의 해제 디렉터리가 있어도 이 표식의 SHA-256이 manifest의 `PackageSha256`과 같을 때만 재사용합니다. 표식이 없거나 해시가 다르거나 manifest가 없으면 지우고 다시 내려받아 검증합니다.
- 업데이트가 성공하면 이번에 적용한 버전의 `downloads`, `extracted`(와 표식)를 삭제하고 `backup/`은 최근 3개(`yyyyMMddHHmmss` 이름)만 남깁니다. 실패하면 재시도를 위해 캐시를 남깁니다. 정리 실패는 경고만 남기고 업데이트 결과에는 영향을 주지 않습니다.

## Mandatory 종료와 롤백

- manifest의 `mandatory`가 `true`이고 `--ack-process-id`가 있으면 파일을 바꾸기 전에 해당 프로세스를 `Kill()`로 종료하고 최대 30초 기다립니다. `ack`가 updater를 자식 프로세스로 띄우므로 프로세스 트리 종료(`Kill(true)`)는 쓰지 않습니다. 따라서 `ack`가 띄운 다른 자식 프로세스는 남을 수 있습니다.
- 종료 권한 오류나 대기 시간 초과는 적용 실패로 처리해 파일을 건드리지 않고 종료 코드 1로 끝납니다.
- 파일 적용이나 마이그레이션 중 오류가 나면 이번 실행에서 바꾼 파일을 `backup/<시각>/<버전>/`의 백업으로 역순 복원하고, 새로 만든 파일은 삭제합니다. `version.json`은 바꾸지 않습니다. 복원 결과는 로그와 `--error-url` 보고 메시지에 남고, 복원 후에도 `ack`는 기동하지 않습니다.
- 마이그레이션 스크립트가 바꾼 DB 등 파일 밖의 변경은 되돌리지 않습니다.
