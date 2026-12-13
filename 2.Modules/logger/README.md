# logger 모듈

## 개요
`logger`는 HandStack 공통 로그 수집 모듈입니다. 다른 모듈이 남긴 프로그램 로그와 거래 로그를 저장하고, 조회 API와 주기 삭제 백그라운드 작업을 제공합니다.

## 책임 범위
- 로그 적재, 목록 조회, 상세 조회 API를 제공합니다.
- MediatR 알림 이벤트를 `LogMessage`로 변환해 저장합니다.
- 명시적으로 등록한 애플리케이션별 로그 데이터 소스를 선택합니다.
- 오래된 로그를 주기적으로 정리합니다.
- 운영 중 장애 추적을 위한 공통 조회 창구를 제공합니다.

## 주요 진입점
- `GET|POST /logger/api/log/insert`
- `GET /logger/api/log/list`
- `GET /logger/api/log/detail`
- 주요 구현 클래스
  - `LogController`
  - `LoggerRequestHandler`
  - `LogDeleteService`

## 주요 디렉터리
- `Areas/logger/Controllers`: `/logger/api/log/*`
- `Events/LoggerRequestHandler.cs`: 이벤트 기반 로그 저장
- `Services/LogDeleteService.cs`: 주기 삭제 백그라운드 서비스
- `SQL`: 로그 스키마/쿼리 관련 리소스

## 계약 및 데이터 자산
- 직접적인 `Contracts` 디렉터리는 없고 `module.json`의 `DataSource`가 로그 저장 계약 역할을 합니다.
- 기본 샘플은 `ApplicationID=HDS`, `TableName=TransactLog`, SQLite 저장소입니다.
- 다른 모듈이 `LogServerUrl`로 이 모듈을 호출하는 구조이므로 사실상 공용 로그 수집 엔드포인트입니다.

## 설정 포인트
- `DataSource`: 애플리케이션별 로그 저장소와 보관 기간
- `DataSource.Schema`: 설정 시 고정 SQL 템플릿 대신 컬럼 정의와 역할 매핑으로 insert/list/detail 쿼리와 최초 DDL을 생성
- `LogDeleteRepeatSecond`: 백그라운드 삭제 주기(SQLite 이외 데이터 소스의 행 삭제용)
- `CircuitBreakFailureThreshold`: 데이터 소스에 로그를 저장하다 연속으로 실패해 저장을 차단하는 횟수입니다. 기본값 5
- `CircuitBreakResetSecond`: 차단을 유지하는 시간(초)입니다. 기본값 30. 이 시간이 지나면 다음 로그 한 건으로 저장을 시험해 성공하면 자동으로 복구합니다.
- `FallbackLogPath`: 차단 중이거나 저장에 실패한 로그를 한 줄씩 남기는 폴더입니다. 기본값 `../log/logger/fallback`
- `DataSource.SQLiteKeepDays` / `SQLiteDeleteAfterDays` / `SQLiteArchiveTime`: SQLite 날짜별 파일 관리 (아래 참고)
- `BusinessServerUrl`: 내부 거래 서버 연결
- `AuthorizationKey` / `AllowClientIP`: `/logger/api/log/insert`, `list`, `detail` 접근 제어입니다. 같은 PC에서 프록시 헤더 없이 들어온 요청, `AuthorizationKey` 헤더 일치, `AllowClientIP`에 등록한 IP만 통과하며 실패하면 400입니다. 다른 서버의 모듈이 이 logger로 로그를 보내려면 그 서버 IP를 `AllowClientIP`에 등록하세요. 키가 비면 `HostAccessID`에서 유도한 값을 씁니다([모듈 직접 호출 접근 제어](../../1.WebHost/ack/README.md#모듈-직접-호출-접근-제어))

### SQLite 날짜별 파일 관리
`DataProvider`가 `SQLite`인 데이터 소스는 항상 로그를 **로그 발생일(CreatedAt) 기준 날짜별 SQLite 파일**에 저장합니다.
날짜별 파일 모드를 끄는 설정은 없습니다. 다만 `ConnectionString`에서 `file:` 경로를 해석할 수 없으면(`Data Source=...` 형식 등) 오류 로그를 남기고 단일 파일로 동작하며 `RemovePeriod`로 행을 삭제합니다. SQLite 이외 provider(SqlServer, Oracle, MySQL, PostgreSQL)는 기존 방식 그대로입니다.

```json
{
    "ApplicationID": "HDS",
    "TableName": "TransactLog",
    "DataProvider": "SQLite",
    "SQLiteKeepDays": 7,
    "SQLiteDeleteAfterDays": 30,
    "SQLiteArchiveTime": "00:10",
    "ConnectionString": "URI=file:../sqlite/HDS/logger/transact.db;Journal Mode=Off;BinaryGUID=False;DateTimeFormat=Ticks;Version=3;"
}
```

| 설정 | 기본값 | 설명 |
|---|---|---|
| `SQLiteKeepDays` | 7 | **오늘 포함** 이 일수만큼 SQLite 파일로 유지. 12/10이면 12/4~12/10 유지, 12/3 이전은 압축 대상. 1 미만이면 7로 보정 |
| `SQLiteDeleteAfterDays` | 30 | **로그 발생일** 기준 이 일수가 지난 압축본 삭제. `0`이면 삭제하지 않음. `SQLiteKeepDays` 이하이면 `SQLiteKeepDays+1`로 보정 |
| `SQLiteArchiveTime` | `00:10` | 압축·삭제를 실행할 매일 시각(HH:mm). 데이터 소스마다 지정하며 형식이 틀리면 `00:10`으로 보정. 이 시각 이후 모듈이 시작되면 밀린 날짜를 바로 처리 |

- **파일명**: `ConnectionString`의 파일명에 날짜를 붙입니다. `transact.db` → `transact_20261202.db`. `{yyyyMMdd}`를 직접 넣어 위치를 지정할 수도 있습니다(`transact-{yyyyMMdd}.db`). 날짜는 폴더명이 아닌 파일명에만 쓸 수 있습니다.
- **WAL**: 날짜별 파일은 연결 문자열의 `Journal Mode`를 `Wal`로 바꾸고, 지정하지 않았으면 `Synchronous=Full`, `BusyTimeout=5000`을 추가합니다. 기존 단일 파일(`transact.db`)은 이전하지 않으며 읽지 않습니다.
- **저장**: 파일이 없으면 만들고 테이블·인덱스를 생성합니다. 오늘 포함 `SQLiteKeepDays` 범위보다 오래된 `CreatedAt`의 로그는 압축된 날짜를 다시 만들지 않도록 **저장하지 않고** 경고만 남깁니다(서킷브레이커는 열리지 않음). 미래 날짜는 오늘 파일에 저장합니다.
- **조회**: `/logger/api/log/list`는 `startedAt`~`endedAt`에 걸친 날짜 파일을 최신 날짜부터 읽어 한 목록(최대 500건)으로 합치고 `LogDate`(yyyy-MM-dd) 컬럼을 추가합니다. 시작일을 생략하면 `SQLiteKeepDays` 범위의 첫 날 0시부터, 종료일을 생략하면 현재 시각까지입니다. 종료일에 날짜만 쓰면 그날 23:59:59.999까지 포함합니다. **압축된 날짜는 조회하지 않으며** 그 범위를 요청하면 경고 로그만 남깁니다. 없는 날짜 파일은 만들지 않습니다.
- **상세**: 날짜별 파일은 `LogNo`가 날마다 1부터 다시 시작하므로 `/logger/api/log/detail?applicationID=HDS&logNo=1&logDate=2026-12-02`처럼 목록의 `LogDate`를 함께 보냅니다. `logDate`를 생략하면 최신 날짜 파일부터 찾아 처음 일치하는 로그를 반환합니다.
- **압축**: `SQLiteArchiveService`가 `SQLiteKeepDays` 이전 파일을 같은 폴더의 `archive/transact_20261201.zip`(`.db` + `manifest.json`)으로 압축합니다. 순서는 WAL 반영·`integrity_check`·건수 확인 → 임시 이름으로 압축 → 압축본을 다시 읽어 SHA256 검증 → 압축 중 원본 변경 여부 확인 → 압축본 확정 → **그 뒤에만** 원본 삭제입니다. 어느 단계든 실패하면 원본을 유지하고 그 날짜 뒤 파일은 처리하지 않으며 10분 뒤 다시 시도합니다. 같은 날짜 압축본이 이미 있으면 덮어쓰지 않고 내용이 같을 때만 원본을 삭제합니다. 압축 폴더의 여유 공간이 원본 크기보다 작으면 중단합니다.
- **삭제**: 압축본 파일명의 날짜가 오늘 − `SQLiteDeleteAfterDays`보다 오래되면 삭제합니다. 12/31에 30일이면 11/30 압축본은 삭제하고 12/1은 유지합니다. `archive` 폴더에서 파일명 패턴(`접두어 + yyyyMMdd + .zip`)과 일치하는 파일만 대상이며 다른 파일은 건드리지 않습니다.
- SQLite 데이터 소스는 `RemovePeriod`(행 삭제)를 쓰지 않습니다. `Schema`(동적 스키마)는 날짜 파일마다 같은 정의로 사용합니다.
- 압축본은 7-Zip, `Expand-Archive` 등으로 풀어 별도 폴더에서 SQLite로 열면 복원할 수 있습니다. 활성 폴더에 같은 이름의 `.db`를 되돌려 놓으면 다음 압축 때 "기존 압축본과 불일치"로 중단되므로 복원 파일은 다른 곳에서 확인합니다.

### 동적 Schema 예시
`Schema`가 없으면 기존 `SQL/*/{Provider}.txt` 경로를 그대로 사용합니다. `Schema`가 있으면 테이블이 없을 때만 아래 정의로 생성하고, 기존 테이블에는 `ALTER`/`DROP`을 수행하지 않습니다.

```json
{
    "ApplicationID": "HDS",
    "TableName": "TransactLog",
    "DataProvider": "SQLite",
    "RemovePeriod": -30,
    "ConnectionString": "URI=file:../sqlite/HDS/logger/transact.db;Journal Mode=Off;BinaryGUID=False;DateTimeFormat=Ticks;Version=3;",
    "IsEncryption": "N",
    "Schema": {
        "Columns": [
            { "ColumnName": "LogNo", "LogicalType": "Long", "Nullable": false },
            { "ColumnName": "ApplicationID", "LogicalType": "String", "Length": 32, "SourceType": "LogMessage", "SourceKey": "ApplicationID", "Required": true },
            { "ColumnName": "GlobalID", "LogicalType": "String", "Length": 50, "SourceType": "LogMessage", "SourceKey": "GlobalID" },
            { "ColumnName": "Message", "LogicalType": "Text", "SourceType": "LogMessage", "SourceKey": "Message" },
            { "ColumnName": "Properties", "LogicalType": "Text", "SourceType": "LogMessage", "SourceKey": "Properties" },
            { "ColumnName": "TraceID", "LogicalType": "String", "Length": 80, "SourceType": "Payload", "SourceKey": "traceId" },
            { "ColumnName": "CreatedAt", "LogicalType": "DateTime", "SourceType": "System", "SourceKey": "NowLocal", "Required": true }
        ],
        "Roles": {
            "PrimaryKey": "LogNo",
            "CreatedAt": "CreatedAt",
            "Message": "Message",
            "Properties": "Properties",
            "GlobalID": "GlobalID"
        }
    }
}
```

`SourceType`은 `LogMessage`, `Payload`, `System`, `Constant`를 지원합니다. `Payload`는 `POST application/json` 요청에서 기존 `LogMessage` 필드가 아닌 추가 JSON 필드만 대상으로 합니다.

## 실행 흐름
1. `dbclient`, `function`, `transact` 같은 모듈이 `/logger/api/log/insert`로 로그를 보냅니다.
2. `logger`는 `ApplicationID` 기준 데이터 소스를 결정합니다.
3. 등록된 데이터 소스에 로그를 적재합니다.
4. `LogDeleteService`가 주기적으로 오래된 로그를 삭제합니다. SQLite 데이터 소스는 `SQLiteArchiveService`가 날짜별 파일을 매일 압축·삭제합니다.

## 운영 메모
- `ApplicationIDCircuitBreakers`에 등록되지 않은 애플리케이션 로그는 거부됩니다.
- SQLite 이외 데이터 소스에서 `/logger/api/log/list`의 `startedAt`을 생략하면 현재 시각 기준 최근 24시간, `endedAt`을 생략하면 현재 시각까지 조회합니다. 날짜만 쓴 `startedAt`은 그날 0시, `endedAt`은 그날 23:59:59.999로 해석하고 비교는 `yyyy-MM-dd HH:mm:ss.fff` 형식으로 맞춰 수행합니다. 결과는 최신순 최대 500건입니다.
- 저장 실패가 `CircuitBreakFailureThreshold`회 연속되면 `CircuitBreakResetSecond` 동안 저장을 차단합니다. 차단 중이거나 저장에 실패한 로그는 버리지 않고 `FallbackLogPath/{ApplicationID}-{yyyyMMdd}.jsonl`에 한 줄(`FallbackAt`, `Reason`, `Log`, `ExtraPayload`)씩 남깁니다. 자동 재저장은 하지 않으므로 원인을 해결한 뒤 필요하면 파일 내용을 확인해 별도로 반영합니다. 동적 `Schema` 데이터 소스는 대체 파일에 기록한 경우에도 DB에 저장하지 못했으므로 insert 호출이 실패(`400`)로 응답합니다.
- 장기 보관 정책은 `RemovePeriod`와 `LogDeleteRepeatSecond`를 함께 조정해야 합니다.

### 실시간 모니터링 명령
#### PowerShell
```powershell
Get-Content -Path "$env:HANDSTACK_HOME\log\app$(Get-Date -Format 'yyyyMMdd').log" -Encoding UTF8 -Wait -Tail 300
Get-Content -Path "$env:HANDSTACK_HOME\log\dbclient\module$(Get-Date -Format 'yyyyMMdd').log" -Encoding UTF8 -Wait -Tail 300
Get-Content -Path "$env:HANDSTACK_HOME\log\dbclient\profile$(Get-Date -Format 'yyyyMMdd').log" -Encoding UTF8 -Wait -Tail 300
Get-Content -Path "$env:HANDSTACK_HOME\log\transact\module$(Get-Date -Format 'yyyyMMdd').log" -Encoding UTF8 -Wait -Tail 300
```

#### 일반 터미널에서 실행
```batch
powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -Path \"$env:HANDSTACK_HOME\log\app$(Get-Date -Format 'yyyyMMdd').log\" -Encoding UTF8 -Wait -Tail 300"
powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -Path \"$env:HANDSTACK_HOME\log\dbclient\module$(Get-Date -Format 'yyyyMMdd').log\" -Encoding UTF8 -Wait -Tail 300"
powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -Path \"$env:HANDSTACK_HOME\log\dbclient\profile$(Get-Date -Format 'yyyyMMdd').log\" -Encoding UTF8 -Wait -Tail 300"
powershell -NoLogo -NoProfile -ExecutionPolicy Bypass -Command "Get-Content -Path \"$env:HANDSTACK_HOME\log\transact\module$(Get-Date -Format 'yyyyMMdd').log\" -Encoding UTF8 -Wait -Tail 300"
```

#### Unix / Linux
```bash
tail -n 300 -f "$HANDSTACK_HOME/log/app$(date +%Y%m%d).log"
tail -n 300 -f "$HANDSTACK_HOME/log/dbclient/module$(date +%Y%m%d).log"
tail -n 300 -f "$HANDSTACK_HOME/log/dbclient/profile$(date +%Y%m%d).log"
tail -n 300 -f "$HANDSTACK_HOME/log/transact/module$(date +%Y%m%d).log"
```

## 빌드 및 작업 명령
```powershell
.\build.ps1
.\task.ps1
```
