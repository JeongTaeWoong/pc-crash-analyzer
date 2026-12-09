# vm-out — VMware 가상 PC 자동 시험 결과

`lab/vmware/` 스크립트가 노트북의 VMware VM 을 켜고 시험을 돌린 결과가 여기에 쌓인다(2026-11-18 ~).
VM 안에서는 참여자판 블랙박스 0.9.0 이 돌고, 시험 스크립트가 단계마다 수동 기록(단축키)을 남긴다.

| 경로 | 내용 |
|---|---|
| `results/<날짜-시각>/run.log` | 한 번 켜서 돌린 묶음의 실행 기록 |
| `results/<…>/gold-<id>.json` | 골드셋 시험 결과(C 대조·I 주입·F 해결, 단계마다 3번). `lab/vmware/make-gold.py` 가 이걸 모아 `engine/data/external/gold-vm-20261202/` 를 만든다 |
| `results/<…>/<순번-시나리오>--<시각-종류>/` | 블랙박스 덤프 한 개. `meta.json`(언제·무엇이 기록을 열었나), `engine-snapshot.json`(엔진 입력) |
| `solutions/solutions.csv` | 한 문제에 해결 방안 여러 개를 차례로 시도한 결과 |
| `conflicts.log` | 시험 중 예상하지 못한 충돌(보안 모듈 등) 기록 |

- 덤프 원본 `events.json`·`snapshot.json`·멈춤 화면 사진(`*.png`)은 합쳐 약 190MB 라 git 에 올리지 않는다(`.git/info/exclude`). 노트북 `vm-out/` 에만 있다.
- `auto/` 는 VM 과 주고받는 실행 상태(다음 묶음 번호, 복사본 스크립트)라 올리지 않는다.
- 가상 PC 라 개인 PC 프로세스 이름·사용자 파일은 들어 있지 않다.
