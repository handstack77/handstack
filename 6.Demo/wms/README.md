# WMS 데모

센서 제조사의 창고 업무를 다룹니다. 도착한 물건을 검수해 로트 번호를 매기고 로케이션에 적치합니다. 출고가 들어오면 오래된 로트부터 예약하고, 바코드로 확인하며 피킹한 뒤 인수자 서명을 받고 넘깁니다.

기능별 설명과 실습은 [WMS 만들기](https://handstack.kr/docs/tutorial/업무데모/wms/)에서 읽을 수 있습니다.

## 실행

설치와 빌드는 [업무 데모 안내](../README.md#실행)를 따릅니다. 실행은 `HANDSTACK_HOME`에 빌드한 `ack`를 씁니다.

```powershell
& "$env:HANDSTACK_HOME\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,command,demo,erp,wms
```

명령 프롬프트(`cmd`)에서는 다음과 같이 실행합니다.

```bat
"%HANDSTACK_HOME%\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,command,demo,erp,wms
```

`command`는 라벨 만들기와 운송 예약에 사용합니다.

## 화면과 거래

| 화면 | 업무 | 살펴볼 기능 |
|---|---|---|
| `WMS000` | 대시보드, 표본 데이터 초기화 | 결과 묶음 4개 조회, 초기화 워크플로 |
| `WMS010` | 로케이션별 재고, 이동, 실사 조정, 로트 이력 | 재고 원장과 트리거, `CHECK` 제약, Excel 내보내기 |
| `WMS011` | 로케이션 찾기 | 팝업과 화면 사이 메시지 |
| `WMS020` | 입고 예정 | 업무 이벤트를 한 번만 반영하는 저장 거래 |
| `WMS021` | 검수, 사진, 적치, 로트 라벨 | `syn_filedropzone`, `repository`, `command` CLI |
| `WMS030` | 재고 할당, 피킹, 출고 취소 | 먼저 입고한 로트부터 나누는 SQL, `W` 워크플로 |
| `WMS031` | 서명, 출고 인계, 운송 예약, 라벨 | `syn_signaturepad`, `before`·`after`·`fallback`, `command` 웹 요청 |
| `WMS040` | 후속 작업과 실패 기록, 받은 이벤트 | `before`·`after`·`fallback`이 호출하는 거래 |

## 외부 프로그램

| 기능 | 필요한 것 | 없을 때 |
|---|---|---|
| 라벨 만들기 | `command` 모듈, `ack`를 실행한 계정의 `PATH`에 있는 `node` | 오류 안내를 표시합니다. 검수, 적치, 인계는 계속할 수 있습니다. |
| 운송 예약 | `command` 모듈, 아래의 운송사 모의 서버 | `운송사 시스템에 연결하지 못했습니다`를 표시합니다. 출고는 완료 상태로 남고 나중에 다시 예약할 수 있습니다. |

운송사 모의 서버는 다른 터미널에서 실행합니다. 예약 내용은 메모리에만 있습니다.

```powershell
node 6.Demo/wms/carrier-server.mjs
```

포트는 `8499`입니다. 환경 변수 `CARRIER_PORT`로 바꾸면 `Contracts/command/HDS/WMS/WMS031.xml`의 주소도 함께 바꿉니다.

## 업무 규칙

- 완제품은 `W01`, 반제품과 원자재는 `W02`에 보관합니다. 창고마다 입고장(`W01-DOCK`), 출고장(`W01-STAGE`), 보관 로케이션이 있습니다.
- 검수 수량이 예정 수량과 다르면 사유를 입력해야 합니다. 예정보다 많이 받을 수는 없습니다.
- 재고는 `WMS_StockMove`에 행을 추가해야만 바뀝니다. 현재고는 0보다 작거나 예약 수량보다 적을 수 없고, 보관 로케이션은 용량을 넘을 수 없습니다.
- 재고는 입고일이 빠른 로트부터 예약합니다. 한 품목이라도 부족하면 출고 전체를 할당하지 않습니다.
- 피킹한 출고를 취소하면 재고를 입고장으로 되돌립니다. 다시 적치하려면 재고 화면에서 옮깁니다.
- WMS의 출고 완료와 ERP의 출하는 서로의 상태를 바꾸지 않습니다. 두 데모를 따로 실행할 수 있게 하기 위한 범위입니다.

## 업무 이벤트

받는 이벤트는 `PURCHASE_RECEIVED`, `PRODUCTION_COMPLETED`(입고 예정), `SALES_CONFIRMED`(출고 등록), `SALES_CANCELED`(출고 취소)입니다. 이미 출고한 수주가 취소되면 출고를 바꾸지 않고 작업 기록에 남깁니다.

만드는 이벤트는 `STOCK_MOVED`입니다. 수량은 항상 양수이고, 종류는 `DocNo` 앞 두 글자로 구분합니다.

| `DocNo` | 뜻 |
|---|---|
| `IB` | 입고 검수 완료 |
| `MV` | 로케이션 이동 |
| `OB` | 출고 인계 완료 |

실사 조정은 이벤트를 만들지 않습니다.

## 점검

```powershell
node 6.Demo/run-scenario.mjs wms
```

표본 데이터를 초기화한 뒤 정상 흐름과 거부 조건을 거래로 직접 확인합니다. `command` 모듈과 `node`가 필요하고, 운송사 모의 서버는 점검 도구가 직접 실행하므로 포트 `8499`를 비워 둡니다.
