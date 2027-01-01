# MES 데모

센서 제조사의 생산 업무를 다룹니다. 생산 요청을 작업지시로 만들고, 설비와 근무 시간에 맞춰 일정을 정하고, 공정별 실적을 등록해 완료합니다. 설비 상태 수집, 품질 분석, 이력 추적도 들어 있습니다.

기능별 설명과 실습은 [MES 만들기](https://handstack.kr/docs/tutorial/업무데모/mes/)에서 읽을 수 있습니다.

## 실행

설치와 빌드는 [업무 데모 안내](../README.md#실행)를 따릅니다. 실행은 `HANDSTACK_HOME`에 빌드한 `ack`를 씁니다.

```powershell
& "$env:HANDSTACK_HOME\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,apibridge,demo,erp,mes
```

명령 프롬프트(`cmd`)에서는 다음과 같이 실행합니다.

```bat
"%HANDSTACK_HOME%\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,apibridge,demo,erp,mes
```

`apibridge`는 설비 상태에 사용합니다. `erp`는 없어도 됩니다. 있으면 ERP에서 확정한 수주를 생산 요청으로 가져올 수 있습니다.

## 화면과 거래

| 화면 | 업무 | 살펴볼 기능 |
|---|---|---|
| `MES000` | 대시보드, 표본 데이터 초기화 | 결과 묶음 4개 조회, `syn_echarts`, 초기화 워크플로 |
| `MES010` | BOM과 공정 순서 | 재귀 SQL, `syn_tree` |
| `MES020` | 생산 요청, 작업지시, 일정 계획 | 업무 이벤트 가져오기, 체크박스 선택 저장, Node.js 함수, JSON 저장 |
| `MES030` | 공정 시작, 실적, 완료 | `BaseFieldRelation`, `syn_barcalender`, 상태 트리거, 완료 워크플로 |
| `MES040` | 설비 상태, 비가동, 종합효율 | `apibridge` 파일 기반 API 서버, `A`와 `D`를 잇는 워크플로 |
| `MES050` | 관리도와 공정 능력 | Python 함수 |
| `MES060` | 생산 실적 검색, 이력 추적 | `<foreach>`, `<filters>`, `syn_filtertagtextlist` |
| `MES070` | 거래 로그 조회 | `logger` 조회 API, 거래 추적 번호 |

## 선택 기능 준비

### Python 함수

`MES050`의 분석에는 Python이 필요합니다. 추가 패키지는 쓰지 않습니다. `HANDSTACK_HOME/modules/function/module.json`에서 다음 두 값을 바꾸고 서버를 다시 시작합니다. 경로는 설치한 Python에 맞게 적습니다.

```json
"EnablePythonDLL": true,
"PythonDLLFilePath": "C:/Python313/python313.dll"
```

켜지 않으면 분석 결과 대신 안내가 나오고, 측정값 등록은 그대로 동작합니다.

### 설비 API 서버

`MES040`의 설비 상태는 `Servers/equipment/api.cs`가 만듭니다. `dotnet run api.cs` 방식으로 실행하므로 .NET SDK 10이 있어야 합니다. 화면의 **서버 시작**을 누르면 `apibridge`가 `127.0.0.1:5181`에 실행합니다. 처음에는 빌드하느라 시간이 더 걸립니다.

서버가 꺼져 있으면 마지막으로 저장한 상태를 표시합니다. `ack`를 끝내기 전에 **서버 중지**를 누르세요. 관리 토큰 `change-this-admin-token`은 학습용 자리표시자이므로, 다른 컴퓨터에서 접근할 수 있는 환경에서는 `Contracts/apibridge/servers/demo-equipment.json`의 값을 바꿉니다.

### 거래 로그

`logger` 조회 API는 기본 설정에서 서버와 같은 컴퓨터의 요청만 받습니다. 다른 컴퓨터에서는 `MES070`에 안내가 나옵니다.

## 업무 규칙

- 작업지시 상태는 계획 → 확정 → 진행 → 완료 순서로 바뀝니다. 계획과 확정 상태에서만 취소할 수 있습니다.
- 모든 공정에 설비와 시각이 정해져야 확정됩니다. 일정은 평일 9~18시에만 배정하고, 알람이 있는 설비는 제외합니다.
- 앞 공정을 끝내야 다음 공정을 시작할 수 있고, 앞 공정의 양품 수량이 다음 공정의 투입 수량이 됩니다.
- 실적은 나누어 등록할 수 있지만 남은 수량을 넘을 수 없습니다. 등록한 실적은 수정하거나 지울 수 없습니다.
- 설비 상태가 알람으로 바뀌면 비가동을 시작하고, 알람이 풀리면 끝냅니다.
- 작업지시를 완료하면 `PRODUCTION_COMPLETED` 이벤트를 남깁니다. 양품이 없으면 남기지 않습니다. 재고 입고는 WMS 데모의 범위입니다.

## 점검

```powershell
node 6.Demo/run-scenario.mjs mes
```

표본 데이터를 초기화한 뒤 정상 흐름과 거부 조건을 거래로 직접 확인합니다. 설비 API 서버는 꺼져 있었다면 시작했다가 다시 중지하고, Python을 켜지 않았다면 관리도 점검만 건너뜁니다.
