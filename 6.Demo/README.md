# HandStack 업무 데모

HandStack 모듈을 실제 업무 흐름으로 보여 주는 예제입니다. 데모마다 독립 모듈 하나로 만들고, 공통 기준정보와 업무 이벤트로 서로 연결합니다.

| 모듈 | ProjectID | 업무 | 상태 |
|---|---|---|---|
| [`demo`](demo/README.md) | `DMO` | 시작 화면, 공통 기준정보, 품목 찾기 | 제공 |
| [`erp`](erp/README.md) | `ERP` | 수주, 출하, 재고, 구매 | 제공 |
| [`mes`](mes/README.md) | `MES` | 작업지시, 설비, 생산 실적 | 제공 |
| [`wms`](wms/README.md) | `WMS` | 입고, 로케이션, 피킹, 출고 | 제공 |
| [`scm`](scm/README.md) | `SCM` | 공급망, 조달, 수요 계획 | 제공 |
| [`acc`](acc/README.md) | `ACC` | 전표, 승인, 마감, 재무제표 | 제공 |
| [`bia`](bia/README.md) | `BIA` | 지표, 분석, 보고서 | 제공 |

데모는 학습용이라 `ack` 기본 모듈 목록, 루트의 `build.*`와 `publish.*`, `rdy`에는 들어 있지 않습니다. 계약에 로그인 검사를 켜지 않았으므로 외부에 공개하는 서버에는 올리지 마세요.

## 실행

1. 저장소 루트에서 `install.*`과 `build.*`를 먼저 실행합니다. 기존에 설치한 환경이라면 데이터 원본 `DEMODB`, `DEMOFN`이 추가된 `dbclient`, `function` 모듈과 `wwwroot` 모듈을 다시 빌드합니다.
2. 데모 모듈을 빌드합니다. 결과는 `HANDSTACK_HOME/modules/<모듈>`에 복사됩니다.

   ```powershell
   ./6.Demo/build.ps1
   # Linux, macOS: ./6.Demo/build.sh
   ```

3. 데모 모듈을 포함해 `ack`를 실행합니다. `--modules`는 기본 목록을 대체하므로 필요한 모듈을 모두 적습니다.

   ```powershell
   & "$env:HANDSTACK_HOME\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,demo,erp
   ```

   명령 프롬프트(`cmd`)에서는 다음과 같이 실행합니다.

   ```bat
   "%HANDSTACK_HOME%\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,demo,erp
   ```

   Linux, macOS에서는 `dotnet "$HANDSTACK_HOME/app/ack.dll"` 뒤에 같은 옵션을 붙입니다. `HANDSTACK_HOME`은 저장소 루트의 `env.*`가 설정합니다. 소스 폴더에서 `dotnet run`으로 실행하면 `HANDSTACK_HOME/modules`의 데모를 찾지 못합니다.

4. `http://localhost:8421/view/DMO/DMO000.html`에서 `표본 데이터 초기화`를 누르고 `열기`를 누릅니다.

초기화는 해당 모듈의 데모 테이블만 지우고 다시 만듭니다. 데이터베이스 파일은 `HANDSTACK_HOME/sqlite/HDS/dbclient/DEMO.db`입니다.

서버가 실행 중일 때 거래 시나리오를 점검합니다. 이 명령도 표본 데이터를 초기화합니다.

```powershell
node 6.Demo/run-scenario.mjs erp
```

다른 주소의 서버는 환경 변수 `HANDSTACK_URL`로 지정합니다.

## 공통 구조

```text
6.Demo/
├─ demo-client.mjs, run-scenario.mjs                거래 점검 도구
├─ demo/                                            시작 화면과 공통 기준정보
└─ <모듈>/
   ├─ <모듈>.csproj                                 DLL 참조, 파일 복사, HANDSTACK_HOME 배포 설정
   ├─ ModuleInitializer.cs                          설정 읽기와 정적 파일 제공
   ├─ Entity/                                       ModuleConfiguration, ModuleConfigJson
   ├─ module.json                                   ModuleID는 폴더 이름과 같게
   ├─ scenario.mjs                                  거래 점검
   ├─ README.md                                     화면, 거래, 기능 안내
   ├─ wwwroot/<모듈>/menu.json                      시작 화면과 메뉴에 표시할 화면 목록
   └─ Contracts/
      ├─ wwwroot/HDS/<ProjectID>/<TransactionID>.html, .js
      ├─ transact/HDS/<ProjectID>/<TransactionID>.json
      ├─ dbclient/HDS/<ProjectID>/<TransactionID>.xml
      └─ function, command, graphclient, prompter, repository, apibridge 가운데 필요한 것
```

데모마다 일반 모듈처럼 프로젝트를 따로 구성하며, 프로젝트끼리 공유하는 C# 코드나 빌드 설정은 없습니다. `ModuleInitializer.cs`는 `module.json`을 `ModuleConfiguration`에 담고 `wwwroot/<모듈>`을 `/<모듈>` 주소로 제공합니다. 계약은 `ack`가 시작할 때 모듈의 `Contracts`에서 `HANDSTACK_HOME/contracts`로 복사합니다.

### 이름 규칙

| 대상 | 규칙 | 예 |
|---|---|---|
| 화면과 거래 ID | `<ProjectID>` + 숫자 3자리. `000`은 대시보드와 초기화 | `ERP030` |
| 기능 ID | 첫 글자는 업무(`L` 목록, `G` 단건, `M` 저장, `U` 변경, `D` 삭제, `Z` 초기화), 둘째 글자는 실행 모듈(`D`, `F`, `W`, `C`, `G`, `P`, `A`), 나머지는 순번 | `LD01`, `GF01`, `UW02` |
| 테이블과 뷰 | `<ProjectID>_` 접두어. 공통 테이블은 `DMO_` | `ERP_SalesOrder` |
| 문서 번호 | `DMO_DocNo`에서 채번 | `SO20270101-001` |
| 데이터 원본 | `dbclient`는 `DEMODB`, C# 함수는 `DEMOFN` | |

`<ProjectID>000`에는 다음 두 기능이 꼭 있어야 합니다.

- `GD00`: 데모 테이블이 있으면 `ReadyYN` 값을 `Y`로 반환합니다. `$demo.start()`가 화면을 열 때 호출하고, `Y`가 아니면 초기화 안내를 표시합니다.
- `ZW01`: 초기화 워크플로입니다. 먼저 `DMO000`의 `ZD01`을 호출해 공통 테이블을 만들고, 자기 테이블과 표본 데이터를 만듭니다. `menu.json`의 `reset`에 같은 ID를 적습니다.

### 데모 사이의 연결

- 거래처, 품목, 창고는 `DMO_Partner`, `DMO_Item`, `DMO_Warehouse`를 함께 씁니다.
- 다른 데모의 테이블을 직접 읽거나 쓰지 않습니다. 업무 결과는 `DMO_Event`에 남기고 필요한 쪽에서 읽습니다. 그래서 데모를 하나만 실행해도 동작합니다.
- 이벤트는 수정하거나 지우지 않습니다. 단, 초기화할 때는 자기 `SourceModule`의 이벤트만 지웁니다.
- `(EventType, DocNo, LineNo)`가 고유하므로, 받는 쪽은 처리한 `EventID`를 자기 테이블에 기록해 중복 처리를 막습니다.
- 이벤트를 만드는 데모가 없을 수 있으므로, 받는 쪽은 이벤트가 없어도 화면을 볼 수 있는 자기 표본 데이터를 준비합니다.

| EventType | 만드는 모듈 | 뜻 | 주로 쓰는 모듈 |
|---|---|---|---|
| `SALES_CONFIRMED` | ERP | 수주 확정. `EventDate`는 납기 | MES, WMS, SCM |
| `SALES_CANCELED` | ERP | 확정했던 수주 취소. 금액은 0 | MES, WMS, SCM |
| `SALES_SHIPPED` | ERP | 출하. 공급가액, 부가세, 매출원가 포함 | ACC, BIA |
| `PURCHASE_RECEIVED` | ERP | 구매 입고. 공급가액, 부가세 포함 | WMS, ACC, BIA |
| `PRODUCTION_COMPLETED` | MES | 생산 완료. 양품 수량과 표준 원가 | WMS, ACC, BIA |
| `STOCK_MOVED` | WMS | 창고 입고, 이동, 출고 완료 | BIA |
| `SUPPLY_PLANNED` | SCM | 조달 계획 확정. `EventDate`는 필요일 | BIA |
| `JOURNAL_POSTED` | ACC | 전표 승인 | BIA |

새 이벤트가 필요하면 이 표에 먼저 추가합니다.

## 기능 배분

같은 기능을 여섯 번 반복하지 않도록 데모마다 깊게 다룰 기능을 나눴습니다. `●`는 그 데모의 교육 문서가 자세히 설명하는 기능, `○`는 사용만 하는 기능입니다.

| 기능 | ERP | MES | WMS | SCM | ACC | BIA |
|---|---|---|---|---|---|---|
| **거래(`transact`)** | | | | | | |
| 입력·출력 묶음, 여러 `seq` 저장 | ● | ○ | ○ | ○ | ○ | ○ |
| `BaseFieldMappings`, `IgnoreResult` | ● | ○ | ○ | | ○ | |
| `BaseFieldRelation` 부모·자식 결과 | | ● | | | | |
| `ValidateRules` | ● | | ○ | | ● | |
| `W` 워크플로와 `Assertions` | ● | ○ | ○ | ○ | ○ | |
| `S` 순차 실행, `FallbackTransaction` | | | | | ● | |
| `Authorize`, `Roles`, `Maskings` | | | | | ● | |
| **SQL(`dbclient`)** | | | | | | |
| `<if>` 동적 조건, 트리거, 뷰 | ● | ○ | ○ | ○ | ○ | ○ |
| `<filters>`, `<foreach>` | | ● | | | | ○ |
| 앞뒤 거래 호출(`before`, `after`, `fallback`) | | | ● | | ○ | |
| 사전 조회(`pretreatment`) | | | | | | ● |
| **함수(`function`)** | | | | | | |
| C# | ● | | | | ○ | |
| Node.js | | ● | | ○ | | |
| Python | | ● | | | | |
| **다른 실행 모듈** | | | | | | |
| `repository` 파일 저장소 | ● | | ○ | | ○ | |
| `logger` 거래 로그 조회 | | ● | | | | |
| `command` CLI·웹 명령 | | | ● | | | |
| `apibridge` 파일 기반 API 서버 | | ● | | ○ | | |
| `graphclient` Cypher | | | | ● | | |
| `forwarder` HTTP 프록시 | | | | ● | | |
| `prompter` LLM 프롬프트 | | | | | | ● |
| **화면** | | | | | | |
| `syn_opengrid` 조회·편집·내보내기 | ● | ○ | ○ | ○ | ○ | ○ |
| 팝업과 화면 사이 메시지 | ● | | ○ | | ○ | |
| `syn_fileclient` 첨부 | ● | | | | ○ | |
| `syn_filedropzone` 끌어다 놓기, `syn_signaturepad` 서명 | | | ● | | | |
| `syn_barcalender` 일정 | | ● | | | | |
| `syn_tree` 트리 | | ○ | | ● | | |
| `syn_echarts`, `syn_chartjs` 차트 | ○ | ○ | | | | ● |
| CSV·인쇄 보고서 | ○ | | | | ● | ● |

`graphclient`, `prompter`, `command`처럼 외부 프로그램이나 API 키가 필요한 기능은 없어도 나머지 화면을 쓸 수 있게 만듭니다. 필요한 준비와 연결하지 못했을 때의 화면을 해당 데모의 README에 적습니다.

## 새 데모 추가

1. `erp` 폴더의 구조를 따라 `<모듈>` 폴더를 만들고 `csproj`, `ModuleInitializer.cs`, `Entity/`, `module.json`, `menu.json`을 작성합니다. 네임스페이스, `ModuleID`, `module.json`의 모듈 경로는 폴더 이름에 맞춥니다.
2. `<ProjectID>000`의 `GD00`, `ZD01`, `ZW01`과 대시보드를 먼저 만들고 시작 화면에서 초기화를 확인합니다.
3. 화면 HTML의 `<head>`에는 `/demo/css/demo.css`, 본문 끝에는 `/demo/js/demo.js`와 `/js/syn.loader.js`를 순서대로 넣습니다. `hook.pageLoad`에서는 `$demo.start('<모듈>', 콜백)`을 호출합니다.
4. `scenario.mjs`에 정상 흐름과 거부되어야 하는 입력을 작성합니다.
5. `handstack.slnx`와 이 문서의 상태 표를 갱신합니다. 시작 화면은 여섯 모듈의 `menu.json`을 찾아 설치된 데모를 자동으로 표시합니다.
6. `handstack-docs`의 `docs/tutorial`에 교육 문서를 추가합니다.

### 계약을 작성할 때 확인할 점

- SQL 값은 `@이름`으로 바인딩합니다. 입력을 `#{}`나 `${}`로 SQL에 넣지 않습니다.
- 저장 거래에서 입력 순서는 SQL의 `seq` 순서와 같습니다. 행이 0개인 목록도 화면에서는 빈 행 하나로 전송되므로, SQL에서 `Flag`나 키 값으로 걸러 냅니다.
- `BaseFieldMappings`의 `TargetFieldID`는 입력에 빈 값으로라도 있어야 합니다. 그리드에서는 숨김 열로 둡니다.
- 여러 사용자가 동시에 처리할 수 있으므로, 화면과 워크플로에서 점검한 규칙도 `CHECK`, 고유 제약, 트리거로 다시 막습니다.
- C# 함수는 C# 10 문법까지 쓸 수 있습니다.
- 그리드는 `syn_opengrid`를 씁니다. `syn_auigrid`는 상용 라이선스가 필요하고, `syn_grid`가 쓰는 Handsontable은 `lib.zip`에 들어 있지 않습니다.
- `syn_opengrid`의 체크박스 열은 `0`, `1`을 숫자로 조회해야 합니다. 문자열 `'0'`은 선택한 것으로 표시됩니다.
