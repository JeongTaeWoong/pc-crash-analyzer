PC Crash Analyzer {VERSION} — USB 묶음 (테스트컴 · 발표컴)
==========================================================

이 폴더째 USB 에 넣는다. 안의 프로그램은 {VERSION} 묶음과 같은 파일이다 (다시 빌드하지 않고 나눠 묶기만 했다).

1. 어느 PC 에 무엇을
----------------------
  모든 PC (테스트컴 1~10번 · 발표컴)   {CORE_ZIP}     {CORE_MB} MB → 풀면 {CORE_UNPACKED_MB} MB
  2번(Blender) 테스트컴에만 더          {BLENDER_ZIP}  {BLENDER_MB} MB → 풀면 {BLENDER_UNPACKED_MB} MB

  발표컴(느린 PC)에는 Blender 를 넣지 않는다.

2. 풀기 — 탐색기의 "압축 풀기"를 쓰지 않는다
--------------------------------------------
  Unpack.bat            core 만 → 바탕 화면\PCA         (2번이 아닌 모든 PC · 발표컴)
  Unpack-Blender.bat    core + Blender → 바탕 화면\PCA   (2번 PC 만)
  Unpack.bat D:\        D:\PCA 에 (경로를 짧게, 또는 복원 프로그램이 되돌리지 않는 드라이브에)

  USB 에서 바로 두 번 누르면 된다. sha256 확인 → 경로 길이 확인 → 풀기 순서이고, 끝나면 "Done" 이 나온다.
  설치하지 않는다(관리자 권한 · 레지스트리 · 자동 시작 없음).

3. 테스트컴 — 번호마다 실행할 것 (바탕 화면\PCA 안에서)
--------------------------------------------------------
  먼저 모든 PC:  Check.bat → OK 두 줄 (FAIL 이면 그 PC 는 쓰지 않는다)
                 Start.bat → [AI 설정]에 API 키 → 앱 닫기

  번호  사고                              시작 파일
  1     Godot 4.3 → 4.5 꺼짐               Station-1-Crash-Godot.bat
  2     Blender 5.1.0 → 5.1.1 꺼짐         Station-2-Crash-Blender.bat      (Unpack-Blender.bat 로 푼 PC)
  3     Notepad++ 8.6.7 → 8.6.8 꺼짐       Station-3-Crash-NotepadPP.bat
  4     Python 3.13.5 → 3.13.6 꺼짐        Station-4-Crash-Python.bat
  5     Chrome + 실제 웹 페이지 느려짐     Station-5-Slow-Chrome-RealPage.bat  (Chrome 필요)
  6     Chrome 탭 꺼짐                     Station-6-TabCrash-Chrome.bat       (Chrome 필요)
  7     Edge + 실제 웹 페이지 느려짐       Station-7-Slow-Edge-RealPage.bat
  8     Chrome + 우리 시험 페이지 느려짐   Station-8-Slow-Chrome-OwnPage.bat   (Chrome 필요)
  9     전원 차단 (사람이 한 번)            Station-9-PowerCut.bat (순서 안내) → 플러그 뽑기 → 다시 켠 뒤 Hardware-After-Reboot.bat
  10    블루스크린 (사람이 한 번 · NotMyFault)  Station-10-BlueScreen.bat (UAC [예] → 한 번 더 묻고 블루스크린 · 재부팅)
                                           → 다시 켠 뒤 Hardware-After-Reboot.bat (UAC [예])
        9 · 10 은 계속 도는 스테이션이 아니라 사람이 하는 한 번짜리다. Station.bat 메뉴에서 9 · 10 을 골라도 같다.
        (예전 이름 Hardware-1-PowerCut.bat · Hardware-2-BlueScreen.bat 도 그대로 있다)

  시작 파일 → 확인 창 [예] (조치 수준 1 을 고르는 자리) → 첫 바퀴가 "해결"로 끝나는 것을 보고 다음 PC 로.
  멈추기: 띠의 [■ 멈추기] · 일시정지 F8 · 한 단계 F9.
  9 · 10 번 PC 에 복원 프로그램이 있으면 재부팅 때 바탕 화면이 되돌려질 수 있다 → Unpack.bat D:\ 로 푼다.

4. 발표컴 (성능이 낮은 PC)
---------------------------
  Unpack.bat (core 만) → Check.bat → Start.bat → [AI 설정]에 키.
  가벼운 순서: 앱 화면 보이기(Start.bat) < 4번 Python(명령줄 프로그램, 그래픽 없음) < 3번 Notepad++
             < 1번 Godot(편집기 창을 띄움 — 그래픽 카드를 쓴다).
  Godot 을 창 없이 돌리려면 PCA 폴더에서 명령 창을 열고:  Station.bat godot-headless
  Blender(2번) · 브라우저 느려짐(5 · 7 · 8)은 느린 PC 에 맞지 않는다.
  리허설 때 그 PC 에서 한 바퀴를 돌려 보고 정한다 (발표컴에서 돌려 본 적은 아직 없다).

5. 막혔을 때
------------
  Unpack.bat 가 바로 닫히거나 "실행 정책" 오류  → zip 을 오른쪽 클릭 → 압축 풀기 → 대상 폴더를 "바탕 화면"으로 바꾼다
                                                (바탕 화면\PCA 가 생긴다. Blender zip 도 같은 대상으로). 느리지만 된다.
  "paths ... characters" (경로가 너무 김)       → Unpack.bat C:\ 또는 Unpack.bat D:\
  "is damaged (sha256 differs)"                 → 그 zip 을 USB 에 다시 복사
  "close the app first"                         → 그 PCA 폴더에서 돌고 있는 앱을 닫고 다시

6. USB 없이 — GitHub 에서 받기 (인터넷이 될 때)
------------------------------------------------
  Windows PowerShell 에 한 줄:
    [Net.ServicePointManager]::SecurityProtocol='Tls12'; iex (irm 'https://github.com/{REPO}/releases/download/{TAG}/Get-PCA.ps1')
  core 를 받아 sha256 확인 뒤 바탕 화면\PCA 에 푼다. (GitHub 릴리스 {TAG} 에 올린 뒤에만 된다.)

7. 끝나면
---------
  [■ 멈추기] → 앱 닫기 → [AI 설정]의 [키 지우기] (또는 PCA\tools\ce-ai\ce-ai.exe key delete) → PCA 폴더 지우기.
