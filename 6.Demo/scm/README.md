# SCM 데모

센서 제조사의 수요 예측, 조달 계획, 공급망 위험 분석을 다룹니다. 판매 이력으로 수요를 예측하고, BOM과 공급 비율에 따라 부족한 수량을 나누고, 공급사에 납기를 확인합니다. 거점 하나가 멈추면 어떤 제품과 고객이 영향을 받는지는 그래프 데이터베이스에서 찾습니다.

기능별 설명과 실습은 [SCM 만들기](https://handstack.kr/docs/tutorial/업무데모/scm/)에서 읽을 수 있습니다.

## 실행

설치와 빌드는 [업무 데모 안내](../README.md#실행)를 따릅니다. 실행은 `HANDSTACK_HOME`에 빌드한 `ack`를 씁니다.

```powershell
& "$env:HANDSTACK_HOME\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,graphclient,forwarder,apibridge,demo,scm
```

명령 프롬프트(`cmd`)에서는 다음과 같이 실행합니다.

```bat
"%HANDSTACK_HOME%\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,graphclient,forwarder,apibridge,demo,scm
```

`graphclient`는 영향 분석, `apibridge`와 `forwarder`는 공급사 납기에 사용합니다.

| 준비 | 사용하는 화면 | 없을 때 |
|---|---|---|
| Neo4j(`graphclient`의 `GRAPH01`) | 영향 분석 | 연결 안내와 **다시 연결** 단추가 나오고 나머지 화면은 그대로 쓸 수 있습니다. |
| 공급사 서버(`scm-supplier`, 5190 포트, .NET 10 SDK) | 공급사 납기 | **서버 시작**을 누르기 전에는 납품 요청이 거부되고 생산 능력과 공지가 비어 있습니다. |
| `forwarder`의 `scm-notice`, `scm-capacity` 주소 | 공급사 납기 | 이전에 빌드한 `forwarder`에는 두 주소가 없으므로 다시 빌드합니다. |

Neo4j는 [graphclient 안내](../../2.Modules/graphclient/README.md)의 Docker 명령으로 실행합니다.

## 화면과 거래

| 화면 | 업무 | 살펴볼 기능 |
|---|---|---|
| `SCM000` | 대시보드, 표본 데이터 초기화 | 결과 묶음 4개 조회, `syn_echarts` |
| `SCM010` | 수요 예측과 조정, ERP 수주 가져오기 | Node.js 함수, 조회·계산·저장 워크플로, 이벤트 중복 방지 |
| `SCM020` | 소요량 계산, 조달 계획 확정 | BOM 전개, 공급 비율 배분, 동시 확정 방지 |
| `SCM030` | 공급망 구조, 공급 중단 | `syn_tree`, 재귀 SQL |
| `SCM031` | 공급망 영향 분석 | `graphclient` Cypher, 관계형 데이터의 그래프 동기화, ECharts 그래프 |
| `SCM040` | 납품 요청, 입고 | `apibridge` 서버 제어와 요청, `forwarder` 중계 |

## 업무 규칙

- 계획 수요는 조정한 예측과 확정 수주 가운데 큰 값입니다.
- 순소요는 `총소요 + 안전재고 - (현재고 + 입고 예정 - 생산 예약)`입니다.
- 구매 품목은 가동 중인 공급사의 비율로 나누고, 공급사마다 최소 수량과 주문 단위로 올립니다.
- 다른 계획이 먼저 확정되면 그 전에 만든 계획은 확정할 수 없습니다. 소요량을 다시 계산해야 합니다.
- 계획을 확정하면 구매 품목마다 `SUPPLY_PLANNED` 이벤트를 남깁니다.
- 생산 품목을 완료 처리하면 바로 아래 자재의 재고가 BOM 수량만큼 줄어듭니다.
- 재고는 계획용으로 따로 관리합니다. ERP 재고와 자동으로 맞추지 않습니다.
- 작성 중인 계획에서 생산 수량을 직접 바꿔도 하위 자재 수량은 다시 계산되지 않습니다. 확정한 뒤 소요량을 계산하면 부족한 자재가 새 계획에 나타납니다.

ERP 표본 데이터를 초기화하면 ERP 이벤트가 새로 만들어집니다. 이미 가져온 수주가 남지 않도록 SCM도 함께 초기화하세요.

공급사 서버가 접수한 납품은 서버 메모리에만 있습니다. 서버를 중지하면 사라지며, 화면에 저장한 약속일은 남습니다.

## 점검

```powershell
node 6.Demo/run-scenario.mjs scm
```

표본 데이터를 초기화하고 정상 흐름과 거부 조건을 확인합니다. 공급사 서버를 시작하며, 실행 중인 Neo4j에서 `Scm`으로 시작하는 라벨의 노드를 지우고 다시 만듭니다. Neo4j가 없으면 환경 변수 `SCM_SKIP_GRAPH`를 `Y`로 지정해 그래프 점검을 건너뜁니다.
