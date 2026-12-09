# VM 골드 결과(vm-out/results/*/gold-*.json)를 건호 골드(engine/data/external/gold-20261125)와 같은 형식으로 묶는다(11/29).
# 쓰는 법: python lab/vmware/make-gold.py            -> engine/data/external/gold-vm-<오늘>/gold_dataset.jsonl + README.md
# - 사례마다 가장 최근 결과를 쓴다(같은 VM 종류 안에서). C·I·F 가 모두 기대대로인 것만 jsonl 에 넣고, 나머지는 README 의 '골드 아님' 표에 적는다.
# - 건호 사례를 VM 에서 다시 한 것(based_on)은 id 앞에 'VM-' 를 붙이고, 출처·신뢰도는 건호 줄을 그대로 따른다.
import glob
import json
import os
import sys
from datetime import date

here = os.path.dirname(os.path.abspath(__file__))
repo = os.path.dirname(os.path.dirname(here))
res_root = os.path.join(repo, 'vm-out', 'results')
kunho = os.path.join(repo, 'engine', 'data', 'external', 'gold-20261125', 'gold_dataset.jsonl')
out_dir = os.path.join(repo, 'engine', 'data', 'external', 'gold-vm-' + date.today().strftime('%Y%m%d'))
if len(sys.argv) > 1:
    out_dir = sys.argv[1]


def load(p):
    with open(p, encoding='utf-8-sig') as f:
        return json.load(f)


base = {}
if os.path.exists(kunho):
    with open(kunho, encoding='utf-8-sig') as f:
        for line in f:
            if line.strip():
                r = json.loads(line)
                base[r['id']] = r

# 사례 id + VM 종류마다 가장 최근 결과
latest = {}
for p in sorted(glob.glob(os.path.join(res_root, '*', 'gold-*.json'))):
    g = load(p)
    if not g.get('phases'):
        continue
    key = (g['id'], g.get('vm', ''))
    g['_dir'] = os.path.basename(os.path.dirname(p))
    if key not in latest or g['_dir'] >= latest[key]['_dir']:
        latest[key] = g


def dump_kind(run_dir, names):
    kinds = []
    for n in names:
        for d in glob.glob(os.path.join(res_root, run_dir, '*--' + n)):
            m = os.path.join(d, 'meta.json')
            if os.path.exists(m):
                kinds.append(load(m).get('kind'))
    return kinds


def dump_paths(run_dir, names):
    out = []
    for n in names:
        hits = sorted(glob.glob(os.path.join(res_root, run_dir, '*--' + n)))
        out.append('vm-out/results/%s/%s' % (run_dir, os.path.basename(hits[0]) if hits else n))
    return out


rows = []
not_gold = []
for (cid, vm), g in sorted(latest.items()):
    meta = g.get('meta') or {}
    ph = {p['phase']: p for p in g['phases']}
    b = base.get(g.get('based_on') or '')
    out_id = ('VM-' + cid) if (g.get('type') == 'env' and g.get('based_on')) else cid
    if vm == '은행6종':
        out_id += '-BANK'
    inj = ph.get('I') or {}
    sig = ' / '.join(sorted({r.get('out', '') for r in inj.get('runs', []) if r.get('out')}))[:400]
    parts = []
    for name in ['C', 'I', 'F', 'I2']:
        if name in ph:
            p = ph[name]
            parts.append('%s %s %s' % (name, p['ok'] if p['expect'] == 'ok' else p['fail'], '정상' if p['expect'] == 'ok' else '증상'))
    summary = '·'.join(parts)
    if not g.get('gold'):
        not_gold.append((out_id, vm, summary, meta.get('culprit', '')))
        continue
    typ = g.get('type')
    kind = {'env': ('메커니즘 재현(VM, 대체 앱·직접 주입, 건호 %s 와 같은 원인)' % g.get('based_on')) if g.get('based_on') else '메커니즘 재현(VM, 대체 앱·직접 주입, 12/02 추가 종류)',
            'bug': '실제 프로그램 버그 재현(VM, 공식 배포본 버그 판·고친 판)',
            'fault': '넣은 문제 재현(VM, FaultLab 을 평범한 이름으로)'}.get(typ, typ)
    i_dumps = (inj.get('dumps') or [])
    row = {
        'id': out_id,
        'tier': 'gold',
        'repro_id': cid,
        'based_on': g.get('based_on') or None,
        'silver_source': (b or {}).get('silver_source') or meta.get('silver_source') or None,
        'symptom': (b or {}).get('symptom') or meta.get('symptom'),
        'cause_category': (b or {}).get('cause_category') or meta.get('cause_category'),
        'culprit': (b or {}).get('culprit') or meta.get('culprit'),
        'confidence': (b or {}).get('confidence') or ('official' if typ == 'bug' else 'controlled'),
        'what_user_did': (b or {}).get('what_user_did') or meta.get('what_user_did'),
        'what_fixed_it': (b or {}).get('what_fixed_it') or meta.get('what_fixed_it'),
        'repro': {
            'date': g.get('date'),
            'pc': 'VMware 가상 PC, Windows 11 Pro (26300), %s' % ('은행 보안 6종 설치' if vm == '은행6종' else '보안 프로그램 없음'),
            'control_ok': (ph['C']['ok'] if 'C' in ph else None),
            'inject_fail': inj.get('fail'),
            'fix_ok': (ph['F']['ok'] if 'F' in ph else None),
            'summary': summary,
            'inject_signature': sig,
            'kind': kind,
            'blackbox': '참여자판 0.9.0: 단계마다 수동 기록 - ' + '; '.join('%s %s' % (k, ','.join(dump_kind(g['_dir'], ph[k].get('dumps') or [])) or '없음') for k in ['C', 'I', 'F', 'I2'] if k in ph),
            'results': 'vm-out/results/%s/gold-%s.json' % (g['_dir'], cid),
            'dumps': {k: dump_paths(g['_dir'], ph[k].get('dumps') or []) for k in ph},
        },
        'collector_kind': (dump_kind(g['_dir'], i_dumps) or [None])[0],
        'significance': None,
        'source': ((b or {}).get('silver_source') or meta.get('silver_source') or '') + '; vm-out/results/%s' % g['_dir'],
    }
    if 'I2' in ph:
        row['repro']['reinject_fail'] = ph['I2']['fail']
    rows.append(row)

os.makedirs(out_dir, exist_ok=True)
with open(os.path.join(out_dir, 'gold_dataset.jsonl'), 'w', encoding='utf-8', newline='\n') as f:
    for r in rows:
        f.write(json.dumps(r, ensure_ascii=False) + '\n')

lines = []
lines.append('# %s — VM에서 재현한 골드 %d건' % (os.path.basename(out_dir), len(rows)))
lines.append('')
lines.append('건호의 `gold-20261125`(실제 PC 10건)와 같은 기준(C 대조·I 주입·F 해결, 단계마다 반복)으로 **VMware 가상 PC**에서 만든 사례다.')
lines.append('만든 도구: `lab/vmware/gold.ps1`(VM 안 시험) → `lab/vmware/make-gold.py`(이 폴더).')
lines.append('')
lines.append('- **평가 전용**이다. 이 사례로 엔진 규칙이나 지시문을 맞추지 않는다.')
lines.append('- 실제 PC가 아니라 가상 PC다. 그래픽·센서·하드웨어 신호는 실제와 다르다. 실제 PC 골드(`gold-20261125`)와 섞어 세지 않고 따로 보고한다.')
lines.append('- 건호 사례를 다시 한 것은 id 앞에 `VM-`을 붙였고 `based_on`에 원래 id가 있다. 증상·원인·해결 문구는 원래 줄을 따른다.')
lines.append('- 건호 골드와 다른 점: 단계마다 블랙박스(참여자판 0.9.0) 수동 기록을 남겨 **덤프가 있다**(`repro.dumps`). 덤프 폴더마다 요약(`meta.json`, `engine-snapshot.json`)은 git 에 있고, 원본(`events.json`, `snapshot.json`, 멈춤 화면 사진)은 용량(약 190MB) 때문에 git 에서 빼고 노트북에만 둔다.')
lines.append('- `confidence`: 건호 사례를 따른 것은 원래 값, 실제 버그는 `official`(공개 이슈·변경 기록), 넣은 문제는 `controlled`.')
lines.append('- `-BANK`가 붙은 id는 은행 보안 프로그램 6종이 깔린 VM에서 같은 사례를 한 것이다.')
lines.append('')
lines.append('## 목록')
lines.append('| id | 원인 | 재현 |')
lines.append('|---|---|---|')
for r in rows:
    lines.append('| %s | %s | %s |' % (r['id'], (r['culprit'] or '').replace('|', '/'), r['repro']['summary']))
if not_gold:
    lines.append('')
    lines.append('## 골드 아님 (기대와 다른 단계가 있음 — jsonl 에 넣지 않음)')
    lines.append('| id | VM | 재현 | 원인 |')
    lines.append('|---|---|---|---|')
    for i, vm, s, c in not_gold:
        lines.append('| %s | %s | %s | %s |' % (i, vm, s, (c or '').replace('|', '/')))
lines.append('')
lines.append('## 형식')
lines.append('`gold_dataset.jsonl`은 건호 골드와 같은 필드에 `based_on`, `repro.dumps`(단계별 덤프 경로), PCL-007 의 `repro.reinject_fail`(I2)을 더했다.')
with open(os.path.join(out_dir, 'README.md'), 'w', encoding='utf-8', newline='\n') as f:
    f.write('\n'.join(lines) + '\n')
print('골드 %d건, 골드 아님 %d건 -> %s' % (len(rows), len(not_gold), out_dir))
