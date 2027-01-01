# BI 데모

여러 업무에서 생긴 이벤트를 모아 지표, 분석, 월간 보고서로 만듭니다. 보고서 해설은 조회한 숫자만 근거로 AI가 초안을 쓰고, 담당자가 확인한 뒤 발행합니다.

기능별 설명과 실습은 [BI 만들기](https://handstack.kr/docs/tutorial/업무데모/bia/)에서 읽을 수 있습니다.

## 실행

설치와 빌드는 [업무 데모 안내](../README.md#실행)를 따릅니다. 실행은 `HANDSTACK_HOME`에 빌드한 `ack`를 씁니다.

```powershell
& "$env:HANDSTACK_HOME\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,prompter,demo,erp,bia
```

명령 프롬프트(`cmd`)에서는 다음과 같이 실행합니다.

```bat
"%HANDSTACK_HOME%\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,prompter,demo,erp,bia
```

`prompter`는 AI 초안을 쓸 때만 필요합니다.

## 화면과 거래

| 화면 | 업무 | 살펴볼 기능 |
|---|---|---|
| `BIA000` | 지표 현황, 12개월 추이, 표본 데이터 초기화 | `<pretreatment>`로 기준 월 계산, 결과 묶음 5개 조회, `syn_echarts`, `syn_chartjs` |
| `BIA010` | 업무 이벤트 수집과 이력 | 실행 전 건수를 읽는 `<pretreatment>`, 여러 번 실행해도 같은 결과가 나오는 수집 |
| `BIA020` | 품목, 거래처, 등급별 매출 비교 | `<pretreatment resultType="Row,List">`, `<filters>`, 차트를 눌러 조건 추가, Excel 내보내기 |
| `BIA030` | 월별 지표 목표 | 그리드 일괄 저장, 조회 결과에 따른 `<if>`, `syn_chartjs` 혼합 차트 |
| `BIA040` | 월간 보고서 작성과 발행 | 번호와 차수 결정, `prompter`의 `<transaction>`, 숫자 확인, 발행본 보관 |
| `BIA041` | 보고서 인쇄 | A4 인쇄, 차트 이미지, CSV |

## 업무 규칙

- 매출과 이익은 `SALES_SHIPPED` 이벤트의 공급가액과 매출원가로 계산합니다. 수주 확정과 취소는 실적에 넣지 않습니다.
- 창고 작업의 수량은 입고(`IB`)와 출고(`OB`)만 더합니다. 로케이션 이동(`MV`)은 물건이 드나든 것이 아니므로 건수에만 넣습니다.
- 다른 데모가 없어도 볼 수 있도록 표본이 들어 있습니다. 이벤트 유형마다 첫 이벤트 날짜 전에는 표본을, 그날부터는 실제 이벤트만 씁니다.
- 수집은 새 이벤트를 추가하고, 다른 데모를 초기화해 사라진 이벤트를 제거합니다.
- 매출, 매출총이익률, 생산 수량은 목표 이상일 때, 구매 금액은 목표 이하일 때 달성입니다.
- 보고서는 끝난 달만 만들 수 있고, 한 달에 작성본은 하나입니다. 해설이 없거나 수집하지 않은 이벤트가 있으면 발행할 수 없습니다.
- 발행하면 당시 숫자를 따로 보관합니다. 그 달의 목표와 보고서는 바꿀 수 없고, 틀린 내용은 정정본으로 다시 발행합니다.

## AI 초안 준비

`Contracts/prompter/HDS/BIA/BIA040.xml`은 `LLM4` 데이터 원본을 씁니다. `HANDSTACK_HOME/modules/prompter/module.json`의 기본값은 이 PC의 Ollama(`http://localhost:11434`)와 `gemma4:26b` 모델입니다. 다른 모델을 쓰려면 `LLM4`의 `ModelID`와 `Endpoint`를 바꾸거나, 계약의 `<datasource>`를 `LLM1`(OpenAI), `LLM2`(Claude), `LLM3`(Gemini)으로 바꾸고 API 키를 설정합니다. 외부 서비스를 쓰면 보고서의 매출과 이익이 그 서비스로 전송됩니다.

`prompter`가 없거나 연결하지 못하면 `BIA040`은 SQL로 만든 규칙 초안을 대신 넣고 이유를 표시합니다. 나머지 기능은 그대로 쓸 수 있습니다.

## 점검

```powershell
node 6.Demo/run-scenario.mjs bia
```

표본 데이터를 초기화한 뒤 정상 흐름과 거부 조건을 거래로 직접 확인합니다. LLM에 연결하지 못하면 AI 초안 생성만 건너뜁니다.
