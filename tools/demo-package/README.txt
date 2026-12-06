PC Crash Analyzer - 시연용 묶음 {VERSION}
만든 때: {BUILT_AT}   소스: {COMMIT}

이 폴더만 있으면 됩니다. .NET, Visual C++ 런타임, 저장소는 필요 없습니다.


1. 준비 (한 번)

  - 이 폴더를 통째로 바탕 화면이나 C:\PCA 같은 곳에 둡니다.
    기록이 이 폴더 안(collector\BlackBox\dumps)에 저장되므로, Program Files 처럼 쓰기가 막힌 곳은 안 됩니다.
  - Check.bat 을 실행합니다. 두 줄 모두 OK 가 나와야 합니다.
    FAIL 이 나오면 화면의 글을 그대로 이 묶음을 만든 사람에게 보내 주세요.
  - (선택) Install.bat 을 실행하면 이 폴더를 %LOCALAPPDATA%\Programs\PcCrashAnalyzer 로 복사하고
    시작 메뉴와 바탕 화면에 바로 가기를 만듭니다. 관리자 권한이 필요 없고, 레지스트리·시작 프로그램을 건드리지 않습니다.
    새 묶음을 그 위에 다시 설치해도 그동안의 기록(dumps)은 남습니다. 지울 때는 Uninstall.bat 입니다.


2. 실행

  - Start-Admin.bat   관리자 권한으로 시작합니다. Windows 가 묻는 창에서 [예] 를 누릅니다.
                      프로그램 시작·종료와 모듈 기록까지 남으므로 시연에는 이쪽을 씁니다.
  - Start.bat         일반 권한으로 시작합니다. 크래시 감지와 기록은 되지만 일부 항목은 "권한 필요"로 남습니다.

  앱에서 [수집 시작] 을 누르면 수집기가 돕니다.
  프로그램이 꺼지면 수집기가 알아서 기록하고, 앱이 그 기록의 검진 결과 화면으로 넘어갑니다.
  직접 기록하려면 Ctrl+Shift+F12 를 누릅니다.
  지난 기록은 [최근 기록 열기] 로, 예시 기록은 [파일 열기...] 로 엽니다 (engine\data\samples).

  반복 시연 (스스로 되풀이하고, 멈춰서 볼 수 있습니다)
  - 앱 머리글의 [시연: 문제 일으키기] 맨 위 "반복: ..." 항목입니다. 이 PC 에 설치된 브라우저(Chrome, Edge, Whale, Brave)가 목록에 나옵니다.
  - 브라우저를 시연 전용 프로필로 켜서 페이지 하나가 CPU 를 계속 쓰게 하고,
    기록 -> 진단 -> 조치(그 브라우저 끝내기) -> PC 부하로 확인 -> 되돌리기(다시 켜기) 를 되풀이합니다. 인터넷은 필요 없습니다.
    시작할 때 조치 수준(일시 조치)을 한 번 묻습니다. 쓰던 브라우저 창은 닫지 않습니다 - 시연이 켠 창만 대상입니다.
    쓰던 같은 브라우저의 창까지 대상이 되면 아무것도 끝내지 않고 멈춥니다. 그럴 때는 다른 브라우저로 하세요.
  - 화면 위 띠의 [일시정지](F8), [한 단계](F9), [멈추기], "단계마다 멈춤" 으로 언제든 세울 수 있습니다.
    F8, F9 는 앱 창이 앞에 있을 때만 듣습니다. 브라우저가 앞에 있으면 띠의 단추를 누르세요.
  - 발표할 PC 에서는 먼저 아무것도 끝내지 않는 리허설을 해 보세요 (끝낼 대상이 시연 창 하나인지 알려 주고 끝납니다):
      app\CrashAnalyzerUI.exe --demo-loop chrome --rounds 1 --plan-only        (chrome 자리에 msedge, whale, brave)
  - 남는 것: %LOCALAPPDATA%\PcCrashAnalyzer\demo (전용 프로필과 페이지), %LOCALAPPDATA%\PcCrashAnalyzer\ce-exec (조치 실행 기록). 지워도 됩니다.

  스테이션 (테스트컴 한 대가 케이스 하나를 사람 없이 계속 되풀이합니다)
  - Station.bat 을 실행하고 번호를 고릅니다. 또는 케이스별 파일을 바로 실행합니다:
      Station-1-Crash-Godot.bat    꺼짐    Godot 4.3 이 그림을 가져오다 꺼짐 (실제 프로그램의 알려진 버그) -> 업데이트 -> 되돌리기
      Station-2-Slow-Chrome.bat    느려짐  Chrome 의 탭 하나가 CPU 를 계속 씀 -> 그 브라우저 끝내기 -> 되돌리기(다시 켜기)
      Station-3-Slow-Edge.bat      느려짐  Edge 로 같은 것   (Whale, Brave 는 Station.bat whale / Station.bat brave)
      Station-4-Freeze.bat         멈춤    시험 프로그램이 다른 프로그램의 대답을 기다리다 '응답 없음' -> 상대만 끝내기 -> 되돌리기
    멈춤 케이스만 시험 프로그램 둘(FaultLab, PrintQueueHelper)로 합니다. 실제 프로그램은 원할 때마다 멈추게 할 수 없어서입니다.
  - 시작할 때 확인 창이 한 번 뜹니다. 거기서 [예] 를 누르는 것이 조치 수준(일시 조치)을 고르는 것입니다. 그 뒤로는 묻지 않습니다.
  - 한 바퀴가 막히면 까닭을 적고, 시연이 켠 것만 닫은 뒤 새 바퀴를 시작합니다. 물어야 하는 일(강제 종료 등)은 하지 않고 '막힘'으로 적습니다.
    세 바퀴 연속으로 막히면 멈추고 까닭을 띠에 남깁니다.
  - 찾아가서 보여 줄 때: 띠의 [일시정지](F8) 로 세우고, [바퀴 기록 보기] 를 누르면 지난 바퀴마다
    탐지 / 진단 1순위 / 조치 / 확인 / 결과 / 걸린 시간이 나옵니다. [조치 기록 폴더] 에는 그 바퀴의 원복 지점과 조치 로그가 있습니다.
    다시 [계속](F8). 끝낼 때는 [멈추기] - 시연이 켠 프로그램을 닫습니다.
  - 도는 동안 화면이 꺼지거나 절전으로 들어가지 않게 Windows 에 요청합니다(전원 설정은 바꾸지 않습니다 - 앱을 닫으면 풀립니다).
    학교 PC 의 잠금 정책까지 막는지는 확인하지 못했습니다. 발표 전에 그 PC 에서 10분쯤 그대로 두고 보세요.
  - 바퀴마다의 기록 파일: %LOCALAPPDATA%\PcCrashAnalyzer\demo\station-<케이스>-<시각>.txt (ROUND 로 시작하는 줄이 바퀴 하나)
  - 한 바퀴는 1분 30초 ~ 2분쯤이고, 바퀴마다 기록 1MB 쯤이 이 폴더의 collector\BlackBox\dumps 에 쌓입니다.


3. AI 설명

  - 검진 결과 화면의 [AI 설명...] 을 누릅니다.
  - 처음에는 [키 등록...] 으로 자기 Anthropic API 키를 넣습니다. 이 묶음에는 키가 들어 있지 않습니다.
    키는 이 PC 의 Windows 계정으로 암호화되어 %LOCALAPPDATA%\PcCrashAnalyzer\ai-key.bin 에 저장됩니다.
  - 창이 보낼 내용과 예상 요금을 먼저 보여 줍니다. [AI 에게 묻기] 를 눌러야 전송됩니다.
  - 인터넷이 필요합니다.


4. 시연이 끝난 뒤

  - 키를 지웁니다: AI 설명 창의 [키 지우기], 또는 tools\ce-ai\ce-ai.exe key delete
  - 이 폴더를 지웁니다 (Install.bat 으로 설치했다면 Uninstall.bat). 그 밖에 남는 것은 %TEMP%\pc_crash_analyzer (검진 세션 파일) 과
    %LOCALAPPDATA%\PcCrashAnalyzer (키, 조치 실행 기록, 설정) 입니다.
  - 이 묶음은 시작 프로그램 등록, 서비스 설치, 레지스트리 변경을 하지 않습니다.
{DEMO_SECTION}

들어 있는 것

  app\                          앱 (CrashAnalyzerUI.exe)
  collector\BlackBox\bin\...    수집기 (BlackBox.exe). 읽기만 하고, 기록 전에는 디스크에 쓰지 않습니다.
  collector\experiments\FaultLab\bin\...   시험 프로그램 (FaultLab.exe). 앱의 [시연: 문제 일으키기] 가 씁니다.
                                자기 프로세스 안에서만 문제를 일으키고 PC 설정을 바꾸지 않습니다.
  Install.bat, Uninstall.bat    이 Windows 사용자용 설치·제거 (Install.ps1)
  engine\build\Release\         규칙 엔진 (crash_engine.exe) 과 Microsoft Visual C++ 런타임 DLL
  engine\data\samples\          예시 기록
  tools\ce-ai\                  AI 설명의 명령 줄 판 (창이 안 될 때 쓰는 예비)
  package.json                  무엇으로 만들었는지와 만든 뒤의 자체 점검 결과

  폴더 이름이 저장소와 같은 것은 앱이 엔진과 수집기를 그 위치에서 찾기 때문입니다. 폴더 구조를 바꾸지 마세요.
