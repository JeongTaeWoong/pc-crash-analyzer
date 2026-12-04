namespace BlackBox.Core;

/// <summary>
/// 프로세스 하나에 대해 "무엇인가"를 말해 주는 사실 (2026-12-04). CPU·메모리 기록의 (pid, 이름)에 덧붙인다.
/// Role = ProcessRole 이 명령줄에서 꺼낸 종류 표시, ParentName = 그 프로세스를 띄운 프로세스의 이름.
/// 어느 칸이든 알 수 없으면 null — 덤프에서는 그 칸을 생략한다.
/// </summary>
public sealed record ProcessDetail(string? Name, string? Role, int? ParentPid, string? ParentName, DateTimeOffset? StartedAt);

/// <summary>
/// 덤프를 만들 때 아직 살아 있는 프로세스의 사실을 묻는 함수. 버퍼의 시작 기록(etw-kernel processStart)에 없는,
/// 덤프 창보다 먼저 켜진 프로세스를 위한 것이다. 못 물으면 예외를 던져도 된다 — 부르는 쪽이 "unavailable" 로 적는다.
/// </summary>
public delegate IReadOnlyDictionary<int, ProcessDetail> ProcessDetailLookup(IReadOnlyCollection<int> pids);
