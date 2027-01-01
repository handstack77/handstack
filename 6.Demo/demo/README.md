# 공통 데모

모든 업무 데모가 함께 쓰는 시작 화면, 공통 기준정보, 품목 찾기 팝업을 제공합니다.

## 실행

설치와 빌드는 [업무 데모 안내](../README.md#실행)를 따릅니다. 실행은 `HANDSTACK_HOME`에 빌드한 `ack`를 씁니다.

```powershell
& "$env:HANDSTACK_HOME\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,demo
```

명령 프롬프트(`cmd`)에서는 다음과 같이 실행합니다.

```bat
"%HANDSTACK_HOME%\app\ack.exe" --port=8421 --modules=wwwroot,transact,dbclient,function,repository,logger,demo
```

다른 데모를 `--modules`에 함께 적으면 시작 화면에 표시됩니다.

## 화면과 거래

| 화면 | 업무 | 살펴볼 기능 |
|---|---|---|
| `DMO000` | 시작 화면, 데모별 표본 데이터 초기화, 최근 업무 이벤트 | `menu.json`으로 설치된 데모 표시, `W` 워크플로 호출, `syn_opengrid` 조회 |
| `DMO010` | 품목 찾기 팝업 | 조건 조회, 화면 사이 메시지로 선택 결과 전달 |

| 거래 | 기능 | 내용 |
|---|---|---|
| `DMO000` | `ZD01` | 공통 테이블 생성과 표본 기준정보 등록 |
| `DMO000` | `GD01` | 공통 테이블이 모두 있으면 `ReadyYN` 값을 `Y`로 반환 |
| `DMO000` | `LD01` | 최근 업무 이벤트 200건 |
| `DMO010` | `LD01` | 사용 중인 품목을 유형(`ItemType`)과 코드·이름(`Keyword`)으로 조회 |

## 공통 데이터

| 테이블 | 내용 |
|---|---|
| `DMO_Partner` | 고객과 공급사 |
| `DMO_Item` | 완제품, 반제품, 원자재 |
| `DMO_Warehouse` | 창고 |
| `DMO_Event` | 데모 사이에 주고받는 업무 이벤트 |
| `DMO_DocNo` | 문서 번호 채번 |

`ZD01`은 표본 기준정보를 처음 값으로 되돌리고, 직접 추가한 행은 남깁니다. 이벤트 형식은 [데모 사이의 연결](../README.md#데모-사이의-연결)을 참고합니다.

## 점검

```powershell
node 6.Demo/run-scenario.mjs demo
```

`--modules`에 `demo`를 넣어 실행한 서버에서 확인합니다. 표본 기준정보를 다시 등록한 뒤 조회 거래를 점검합니다.
