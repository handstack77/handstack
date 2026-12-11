# dbplatform

사업자(테넌트)별 데이터베이스를 Docker Compose 서비스로 만들고 관리하는 CLI입니다. 실행 파일 이름은 `dbp`이며 `docker`(Docker Compose 포함)가 필요합니다. 지원 엔진은 `sqlserver`, `mysql`, `mariadb`, `postgres`, `oracle`입니다.

## 명령

```powershell
dbp docker create --tenant=t1 --engine=postgres --db=appdb --user=appuser --password-stdin
dbp docker list
dbp docker status --tenant=t1
dbp docker stop --tenant=t1
dbp docker start --tenant=t1
dbp docker backup --tenant=t1 --out=D:/backup
dbp docker restore --tenant=t1 --file=D:/backup/t1.bak --replace
dbp docker remove --tenant=t1 --keep-volume
```

`docker` 대신 별칭 `d`를 쓸 수 있습니다.

## 데이터 위치

- 기본 위치는 `%HANDSTACK_HOME%/data/dbp`이며 테넌트별 파일(`.env`, compose 파일, 메타데이터, 백업)은 `tenants/<테넌트>/`에 저장됩니다. 도구를 다시 배포해도 실행 파일 폴더가 아니므로 데이터가 사라지지 않습니다.
- `--root=<경로>`를 `docker` 명령에 주면 다른 위치를 사용합니다. `HANDSTACK_HOME`이 없고 `--root`도 없으면 오류로 끝납니다.
- 이전 버전은 `tools/dbplatform` 실행 파일 폴더의 `dbp/tenants`에 저장했습니다. 그 위치에 테넌트가 있으면 자동으로 옮기지 않고 안내만 출력하므로 필요하면 `data/dbp/tenants`로 직접 옮기세요.

## 비밀번호와 포트

- 비밀번호는 `--password-stdin`(표준 입력 첫 줄) 또는 환경 변수 `DBP_PASSWORD`로 전달하는 것을 권장합니다. `--password`는 프로세스 목록에 노출될 수 있어 경고를 출력합니다. 비밀번호가 비어 있거나 줄바꿈이 있으면 거부합니다.
- 컨테이너 포트는 기본적으로 `127.0.0.1`(같은 PC)에만 열립니다. 다른 PC에서 접속해야 할 때만 `--bind=0.0.0.0` 또는 특정 IPv4 주소를 지정하고 방화벽을 함께 점검하세요. 호스트 포트는 `--port`로 바꿉니다.
- 생성 중 `docker compose up`이 실패하거나 예외가 나면 `down -v`와 테넌트 디렉터리 삭제까지 정리하므로 같은 이름으로 다시 만들 수 있습니다.
