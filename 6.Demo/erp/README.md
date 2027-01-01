# ERP 데모

센서 제조사의 영업과 구매 업무를 다룹니다. 수주를 등록해 여신 한도를 확인하고, 출하하면 재고가 줄고, 재고가 안전재고보다 적으면 발주하고 입고합니다.

기능별 설명과 실습은 [ERP 만들기](https://handstack.kr/docs/tutorial/업무데모/erp/)에서 읽을 수 있습니다.

## 실행

설치와 빌드는 [업무 데모 안내](../README.md#실행)를 따릅니다. 실행은 `HANDSTACK_HOME`에 빌드한 `ack`를 씁니다.

```powershell
& "$env:HANDSTACK_HOME\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,demo,erp
```

명령 프롬프트(`cmd`)에서는 다음과 같이 실행합니다.

```bat
"%HANDSTACK_HOME%\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,demo,erp
```

## 화면과 거래

| 화면 | 업무 | 살펴볼 기능 |
|---|---|---|
| `ERP000` | 대시보드, 표본 데이터 초기화 | 결과 묶음 4개 조회, `syn_echarts`, 초기화 워크플로 |
| `ERP010` | 거래처와 여신 한도 | 그리드 일괄 저장(`Flag`), 거래 이력에 따른 삭제와 사용 중지 |
| `ERP020` | 품목, 재고 원장, 실사 조정 | `<if>` 조건, 목록과 상세, Excel 내보내기, 원장과 트리거 |
| `ERP030` | 수주 확정, 출하, 취소 | `W` 워크플로, `Assertions`, 상태 전이 |
| `ERP031` | 수주 등록, 견적, 첨부 | 채번과 `BaseFieldMappings`, `ValidateRules`, C# 함수, 품목 팝업, 파일 저장소 |
| `ERP040` | 발주 제안, 발주, 입고 | 체크박스 선택 저장, 공급사별 문서 분할 |

## 업무 규칙

- 등급별 기본 할인율은 A 5%, B 3%, C 0%이며, 한 품목을 50개 이상 주문하면 3%p, 100개 이상 주문하면 5%p를 더합니다. 견적 함수는 10%까지만 제안하고, 담당자는 30%까지 직접 입력할 수 있습니다.
- 공급가액과 부가세는 원 미만을 버립니다.
- 미수금은 확정과 출하 수주의 부가세 포함 합계입니다. 수금 처리는 회계 데모의 범위입니다.
- 출하는 수주 전체를 한 번에 처리합니다. 부분 출하는 다루지 않습니다.
- 재고는 `ERP_StockLedger`에 행을 추가해야만 바뀝니다. 원장은 수정하거나 지울 수 없고, 잘못된 재고는 실사 조정으로 바로잡습니다.

## 점검

```powershell
node 6.Demo/run-scenario.mjs erp
```

표본 데이터를 초기화한 뒤 정상 흐름과 거부 조건을 거래로 직접 확인합니다.
