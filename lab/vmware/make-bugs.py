# lab/vm(정태웅)의 packages.json·scenarios.json 에서, 공식 압축 파일 하나로 재현되는 실제 버그 시나리오를 골라
# VMware 자동 시험(boot.ps1 의 'bug <id>')이 읽는 bugs.json 을 만든다. 2026-11-26 송민석.
#   python3 lab/vmware/make-bugs.py   ->  lab/vmware/bugs.json 과 vm-out/auto/bugs.json
# 고르지 않은 것: Godot·Blender(이슈 첨부 파일이 필요), Notepad++(GUI 조작 스크립트), 시스템 작업·부하 시나리오(FaultLab).
import json, os, sys
here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.dirname(os.path.dirname(here))
pk = json.load(open(os.path.join(repo, 'lab/vm/packages.json'), encoding='utf-8-sig'))['packages']
sc = json.load(open(os.path.join(repo, 'lab/vm/scenarios.json'), encoding='utf-8-sig'))['scenarios']
pick = ['real-node-rmsync', 'real-node-cpsync', 'real-python-setlocale', 'real-git-maintenance', 'real-ahk-alttab',
        'fixed-python-setlocale', 'fixed-git-maintenance', 'fixed-ahk-alttab']
# 체크섬이 packages.json 에 없는 압축 파일은 안의 exe 전자서명으로 확인한다
signer = {'python-3.13.5': {'file': 'python.exe', 'subject': 'Python Software Foundation'}}
out = {'note': 'make-bugs.py 가 lab/vm 의 packages.json·scenarios.json 에서 만든 파일. 직접 고치지 말 것.', 'packages': {}, 'bugs': {}}
for sid in pick:
    s = sc[sid]
    for pid in s['packages']:
        p = pk[pid]
        if len(p.get('copy', [])) != 1:
            sys.exit(f'{pid}: copy 가 하나가 아니라 이 방식으로 옮길 수 없음')
        files = []
        for f in p.get('files', []):
            if 'lines' not in f:
                sys.exit(f'{pid}: {f["dest"]} 는 lines 가 아님')
            files.append({'dest': f['dest'], 'lines': f['lines']})
        e = {'url': p['official_url'], 'dest': p['copy'][0]['dest'], 'files': files, 'version': p['version'], 'product': p['product']}
        if p.get('sha256_archive'): e['sha256'] = p['sha256_archive'].upper()
        elif pid in signer: e['signer'] = signer[pid]
        else: sys.exit(f'{pid}: 체크섬도 서명 확인도 없음')
        out['packages'][pid] = e
    r = s['recipe']
    out['bugs'][sid] = {
        'title': s.get('title', ''), 'packages': s['packages'], 'exe': r['exe'], 'args': r.get('args', []), 'cwd': r.get('cwd'),
        'timeout_sec': r.get('timeout_sec', 120), 'expect_dump_kind': s.get('expect_dump_kind'), 'expect_ok': bool(r.get('expect_ok')),
        'culprit': (s.get('truth') or {}).get('culprit'), 'known_issue': (s.get('truth') or {}).get('known_issue'),
    }
# 넣은 문제(FaultLab) 시나리오: plugin(네이티브 DLL, 빌드 안 됨)과 busy-*(배경 프로그램 묶음 필요)는 뺀다. idle 은 '문제 없음' 사례.
al = json.load(open(os.path.join(repo, 'lab/vm/aliases.json'), encoding='utf-8-sig'))['aliases']
out['aliases'] = [{'id': a['id'], 'exe': a['exe'], 'dir': a['dir'], 'title': a['title']} for a in al]
out['faults'] = {}
for sid, s in sc.items():
    if s.get('kind') == 'idle' and not s.get('pre_collector_sec'):
        out['faults'][sid] = {'kind': 'idle', 'title': s.get('title', ''), 'idle_sec': s.get('idle_sec', 300), 'truth': s.get('truth')}
        continue
    if s.get('kind') != 'fault' or sid.startswith('busy-'):
        continue
    f = s['fault']
    if f['mode'].startswith('plugin'):
        continue
    out['faults'][sid] = {'kind': 'fault', 'title': s.get('title', ''), 'mode': f['mode'], 'args': f.get('args', []),
                          'mem_percent': f.get('mem_percent'), 'args_after_mb': f.get('args_after_mb', []),
                          'timeout_sec': f.get('timeout_sec', 300), 'mark': s.get('mark'), 'expect_dump_kind': s.get('expect_dump_kind'),
                          'truth': s.get('truth')}
# 공개 버그 보고에서 따로 고른 것(extra-bugs.json)을 합친다
ex = json.load(open(os.path.join(here, 'extra-bugs.json'), encoding='utf-8'))
out['packages'].update(ex['packages'])
out['bugs'].update(ex['bugs'])
for path in [os.path.join(here, 'bugs.json'), os.path.join(repo, 'vm-out/auto/bugs.json')]:
    with open(path, 'w', encoding='utf-8') as fh:
        json.dump(out, fh, ensure_ascii=False, indent=1)
print('bugs:', ', '.join(out['bugs']), '| packages:', ', '.join(out['packages']))
print('faults:', ', '.join(out['faults']))
