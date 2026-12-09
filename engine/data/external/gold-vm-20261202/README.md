# gold-vm-20261202 — VM에서 재현한 골드 29건

건호의 `gold-20261125`(실제 PC 10건)와 같은 기준(C 대조·I 주입·F 해결, 단계마다 반복)으로 **VMware 가상 PC**에서 만든 사례다.
만든 도구: `lab/vmware/gold.ps1`(VM 안 시험) → `lab/vmware/make-gold.py`(이 폴더).

- **평가 전용**이다. 이 사례로 엔진 규칙이나 지시문을 맞추지 않는다.
- 실제 PC가 아니라 가상 PC다. 그래픽·센서·하드웨어 신호는 실제와 다르다. 실제 PC 골드(`gold-20261125`)와 섞어 세지 않고 따로 보고한다.
- 건호 사례를 다시 한 것은 id 앞에 `VM-`을 붙였고 `based_on`에 원래 id가 있다. 증상·원인·해결 문구는 원래 줄을 따른다.
- 건호 골드와 다른 점: 단계마다 블랙박스(참여자판 0.9.0) 수동 기록을 남겨 **덤프가 있다**(`repro.dumps`). 덤프 폴더마다 요약(`meta.json`, `engine-snapshot.json`)은 git 에 있고, 원본(`events.json`, `snapshot.json`, 멈춤 화면 사진)은 용량(약 190MB) 때문에 git 에서 빼고 노트북에만 둔다.
- `confidence`: 건호 사례를 따른 것은 원래 값, 실제 버그는 `official`(공개 이슈·변경 기록), 넣은 문제는 `controlled`.
- `-BANK`가 붙은 id는 은행 보안 프로그램 6종이 깔린 VM에서 같은 사례를 한 것이다.

## 목록
| id | 원인 | 재현 |
|---|---|---|
| VM-PCL-001 | _JAVA_OPTIONS 환경 변수(다른 프로그램·이전 설정이 남긴 힙 옵션) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PCL-002 | PYTHONHOME 환경 변수(이전 설치 경로를 가리킴) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PCL-003 | NODE_OPTIONS에 남은 --require (VS Code js-debug bootloader.js) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PCL-004 | PATH에서 C:\Windows\System32 누락 | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PCL-005 | Windows 수동 프록시 설정 잔존(VPN·프록시 도구가 남김) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PCL-006 | Windows Script Host 비활성화(…\Windows Script Host\Settings\Enabled=0) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PCL-007 | Windows 긴 경로 미지원(LongPathsEnabled=0, 기본값) | I 3/3 증상·F 3/3 정상·I2 3/3 증상 |
| VM-PCL-008 | hosts 파일의 리디렉션 항목(다른 프로그램·광고 차단·악성코드가 추가) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PCL-009 | Image File Execution Options의 Debugger 값(잘못된 디버거 경로) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-BUG-AHK | AutoHotkey64.exe | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-BUG-GIT | git.exe | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-BUG-PY | python.exe | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-BUG-SQLITE | sqlite3.exe | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-CONF-01 | 다른 프로그램이 같은 포트(8080)를 이미 사용 | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-CONF-02 | 다른 프로그램이 파일을 독점으로 열어 둠(동기화·백업·편집 프로그램) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-CONF-03 | 방화벽(보안 프로그램)의 나가는 연결 차단 규칙이 이 앱을 막음 | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-ENV-01 | HTTPS_PROXY 환경 변수 잔존(프록시·VPN·개발 도구가 남김) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-ENV-02 | GIT_SSL_CAINFO 환경 변수가 지워진 인증서 파일을 가리킴(예전 회사·학교 인증서 설정 잔존) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-ENV-03 | PYTHONPATH 가 같은 이름의 모듈(json.py)이 있는 폴더를 가리킴 | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-ENV-04 | PATHEXT 에서 .EXE 누락(설치 프로그램·스크립트가 덮어씀) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-ENV-05 | TEMP·TMP 환경 변수가 없는 폴더를 가리킴(정리 프로그램이 폴더를 지움·이전 설정 잔존) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-FAULT-CPU | CloudNoteSync.exe (Dalmaru Soft/Notes) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-FAULT-CRASH | ThumbCacheBuilder.exe (Narae Works/Viewer) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-FAULT-HANG | MediaIndexer.exe (Oreum Labs/MediaLibrary) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PERM-01 | 폴더에 쓰기 거부 권한(Everyone 거부)이 걸림(보안 도구·잘못된 권한 정리) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-PERM-02 | 설정 파일에 읽기 전용 속성이 걸림(백업·복사 과정에서) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-SEC-02 | PowerShell 실행 정책이 Restricted(보안 도구·정리 스크립트가 바꿔 둠) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-STATE-01 | 꺼진 git(또는 편집기·백업 도구)이 남긴 .git\index.lock | C 3/3 정상·I 3/3 증상·F 3/3 정상 |
| VM-STATE-02 | 사용자 .gitconfig 가 깨짐(편집 중 저장 실패·도구가 잘못 씀) | C 3/3 정상·I 3/3 증상·F 3/3 정상 |

## 골드 아님 (기대와 다른 단계가 있음 — jsonl 에 넣지 않음)
| id | VM | 재현 | 원인 |
|---|---|---|---|
| VM-PCS-032 | 보안없음 | C 3/3 정상·I 0/3 증상·F 3/3 정상 | Windows Defender 제어된 폴더 액세스(CFA) |
| VM-SEC-01 | 보안없음 | C 3/3 정상·I 3/3 증상·F 0/3 정상 | 인터넷에서 받은 파일 표시(Zone.Identifier, MOTW) + 실행 정책 RemoteSigned |
| VM-SEC-03 | 보안없음 | C 3/3 정상·I 0/3 증상·F 3/3 정상 | 소프트웨어 제한 정책(SRP) 경로 규칙이 그 폴더의 프로그램을 막음(회사·보안 도구 정책 잔존) |
| VM-SYS-01 | 보안없음 | C 3/3 정상·I 1/3 증상·F 1/3 정상 | PC 시계가 크게 틀어짐(배터리 방전·시간 동기화 꺼짐) -> 인증서 기간 검사 실패 |
| VM-SYS-02 | 보안없음 | C 0/3 정상·I 3/3 증상·F 0/3 정상 | 문서 폴더 위치(User Shell Folders\Personal)가 없는 폴더를 가리킴(OneDrive 백업을 끈 뒤 남은 경로) |
| VM-SYS-03 | 보안없음 | C 3/3 정상·I 3/3 증상·F 0/3 정상 | 인쇄 스풀러 서비스가 꺼져 있음(최적화 도구·보안 권고로 꺼 둠) |
| VM-UPD-01 | 보안없음 | C 0/3 정상·I 3/3 증상·F 0/3 정상 | 루트 인증서가 갱신되지 않음(Windows 루트 인증서 자동 업데이트가 꺼져 새 인증 기관 ISRG Root X1 이 없음) |

## 알아 둘 점
- **VM-PCL-001 은 건호 PCL-001 과 주입 값이 다르다.** 건호는 `_JAVA_OPTIONS=-Xms16g`(실제 메모리 할당 실패)였고, VM 에서는 이 값이 가상 PC 의 페이지 파일을 16GB 키워 노트북 디스크를 채워서 `-Xms2g -Xmx1g`(남은 힙 옵션끼리 어긋나 JVM 이 바로 실패)로 바꿨다. 원인(남은 `_JAVA_OPTIONS`)과 해결(삭제)은 같고 증상 문구만 다르다.
- **PCS-032(Defender 제어된 폴더 액세스)는 VM 에서 재현되지 않았다.** CFA 를 켜도 임시 앱(SaveDummy)의 문서 폴더 저장이 막히지 않았다(I 0/3). VM 의 Defender 실시간 보호 상태나 문서 폴더 위치 때문일 수 있으나 확인하지 못했다. 실제 PC 골드(건호 PCS-032)를 쓴다.
- **일부 단계 덤프의 첫 기록은 사례와 무관한 Windows 오류 보고다.** VM-PCL-002 의 C·I, VM-PCL-004 의 C, VM-ENV-04 의 C 덤프는 수동 기록보다 먼저 WER 1001 `WindowsWcpOtherFailure3`(Windows 구성 요소 서비스의 압축 해제 실패, `P2: wcp\rtllib\win32lib\delta_library.cpp`)가 기록을 열었다(`kind: crash-1001`). 정상이어야 하는 C 단계에도 있어 배경 잡음이다. 같은 덤프에 사례 시점 상태는 그대로 들어 있으니, 평가 때 이 1001 을 원인 후보로 잡으면 오탐으로 본다. 참여자판 수집기가 이 이벤트를 프로세스 `10.0.26100.9971:1`·모듈 `428` 로 파싱하는 문제는 따로 보고함.
- VM-PCL-007 의 F, VM-PCL-009 의 C 단계는 수동 기록을 보냈지만 150초 안에 덤프가 생기지 않아 덤프가 없다(`repro.dumps` 가 빈 목록). VM-PCL-002 의 `collector_kind`(crash-1001)는 위 잡음 기록의 종류다.
- 재현 중 바꾼 것(같은 사례 반복이 서로 섞이지 않게): VM-BUG-GIT 은 실행마다 저장소·설정 잠금 파일을 지움, VM-FAULT-CRASH 는 .NET 첫 실행이 느려 기다리는 시간을 6분으로, PCL-005 는 프록시를 뺄 때 저장된 연결 설정까지 지움, 인터넷이 필요한 사례는 시작 전에 연결을 확인.

- **12/05 추가 10건(id 가 VM-ENV·VM-CONF·VM-PERM 로 시작)은 건호 사례에 없는 종류**다(`based_on` 없음). `cause_category`: 남은 설정·환경 변수 `E`, 프로그램끼리 자원 다툼 `resource_conflict`(포트·파일 잠금), 보안 차단 `security_block`(방화벽 규칙), 권한 `permission`(폴더 거부·읽기 전용). 출처(`silver_source`)는 그 동작을 설명한 공식 문서다(실제 사용자 사례 글이 아님).
- 추가 10건 재현 중 바꾼 것: VM-ENV-05 는 PowerShell 임시 파일 만들기로는 증상이 안 나서 cmd 가 `%TEMP%` 에 파일을 쓰는 방식으로, VM-CONF-01 은 처음에 IPv4 만 잡아 node(IPv6)와 충돌하지 않아 IPv4·IPv6 둘 다 잡게, VM-CONF-03 은 한 번 VM 인터넷이 끊겨 건너뛴 뒤 다시 함.

- **12/08 추가 3건(VM-SEC-02, VM-STATE-01, VM-STATE-02)도 건호 사례에 없는 종류**다. `cause_category`: 보안 정책 차단 `security_block`(PowerShell 실행 정책 Restricted), 꺼진 프로그램이 남긴 흔적 `stale_state`(git `index.lock`), 깨진 설정 파일 `corrupt_config`(`.gitconfig`).
- 12/08 에 같이 시도했지만 골드가 아닌 것(위 '골드 아님' 표)과 이유:
  - VM-SEC-03(소프트웨어 제한 정책): Windows 11 VM 에서 경로 규칙을 넣어도 실행이 막히지 않았다(I 0/3). 재현 안 됨.
  - VM-SYS-01(시계 3년 앞당김): 연결이 실패한 것이 1/3 뿐이다. VMware 가 VM 시계를 다시 맞춘 것으로 보이나 확인하지 못했다.
  - VM-SYS-02(문서 폴더 위치): VM 의 원래 문서 폴더 경로부터 없는 폴더라 정상이어야 하는 C 단계가 실패했다. 시험 준비의 문제라 다시 한다.
  - VM-SEC-01(인터넷 표시), VM-SYS-03(인쇄 스풀러): I 단계 증상은 3/3 났지만 F 단계 확인이 시간 초과로 끝났다. 원인을 확인 중이고 다시 한다.
  - VM-UPD-01(루트 인증서 미갱신): 그 시간 동안 VM 이 시험 사이트 이름을 찾지 못해(DNS) C 단계부터 실패했다. VM-UPD-02(.NET 옛 TLS 설정)는 인터넷이 안 돼 건너뛰어 표에도 없다. 둘 다 다시 한다.

## 형식
`gold_dataset.jsonl`은 건호 골드와 같은 필드에 `based_on`, `repro.dumps`(단계별 덤프 경로), PCL-007 의 `repro.reinject_fail`(I2)을 더했다.
