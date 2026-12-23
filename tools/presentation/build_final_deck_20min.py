"""Build the 12/11 final deck in the 20-minute form the owner set on 12/9 evening (see docs/handoff.md 0절 (72)):
인사 · 소개 영상(1분) -> 간단한 소개(문제 · 구조 · 화면 · 설정 · 테스트컴) -> 장점 ① LLM · Claude Code 와의 차이(정확도 · 비용 · 해결 능력,
일반 사용자가 어려운 곳) -> 장점 ② 그것을 위한 실험 · 역할을 나눈 과정 · 신뢰도(데이터와 알고리즘) -> 예상과 달랐던 점(극복 · 아쉬움)
-> 데이터가 쌓이며 풀린 것과 발전 가능성 -> 초기 KPI 로 결론. 슬라이드만 읽어도 이해되게(부록의 근거가 본문).
Base: the 12/6 deck with its numbers updated (7조_1211_최종발표.pptx) - theme, layouts and nine slides are kept.
    uv run --no-project --with python-pptx python build_final_deck_20min.py <base.pptx> <out.pptx> <images.json>
images.json: {"trace": png, "ui_main": png, "ui_bb": png, "ui_ai": png} (pictures taken on the owner's PC, kept outside the repo)."""
import json
import sys

from PIL import Image
from pptx import Presentation
from pptx.chart.data import CategoryChartData
from pptx.dml.color import RGBColor
from pptx.enum.chart import XL_CHART_TYPE, XL_LABEL_POSITION, XL_MARKER_STYLE
from pptx.enum.dml import MSO_LINE, MSO_THEME_COLOR as T
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR, PP_ALIGN
from pptx.util import Inches, Pt

BASE, OUT = sys.argv[1], sys.argv[2]
IMG = json.loads(open(sys.argv[3], encoding="utf-8").read()) if len(sys.argv) > 3 else {}
TX1, TX2, BG1, BG2 = T.TEXT_1, T.TEXT_2, T.BACKGROUND_1, T.BACKGROUND_2
A1, A2, A3, A4, A5 = T.ACCENT_1, T.ACCENT_2, T.ACCENT_3, T.ACCENT_4, T.ACCENT_5
GRID = RGBColor(0xD3, 0xDC, 0xD7)

prs = Presentation(BASE)
L = {l.name: l for l in prs.slide_layouts}
CONTENT, DARK = L["CONTENT"], L["DARK"]
old = list(prs.slides)


def I(v):
    return Inches(v)


def text(slide, x, y, w, h, lines, size=16, bold=False, color=TX1, align=PP_ALIGN.LEFT, anchor=MSO_ANCHOR.TOP, name=None, space=0):
    s = slide.shapes.add_textbox(I(x), I(y), I(w), I(h))
    tf = s.text_frame
    tf.word_wrap = True
    tf.margin_left = tf.margin_right = tf.margin_top = tf.margin_bottom = 0
    tf.vertical_anchor = anchor
    for i, line in enumerate(lines if isinstance(lines, list) else [lines]):
        p = tf.paragraphs[0] if i == 0 else tf.add_paragraph()
        p.alignment = align
        if space:
            p.space_after = Pt(space)
        for t, o in (line if isinstance(line, list) else [(line, {})]):
            r = p.add_run()
            r.text = t
            f = r.font
            f.size = Pt(o.get("size", size))
            f.bold = o.get("bold", bold)
            f.color.theme_color = o.get("color", color)
    if name:
        s.name = name
    return s


def box(slide, x, y, w, h, fill=BG2, shape=MSO_SHAPE.ROUNDED_RECTANGLE, line=None, radius=0.06, dash=False):
    s = slide.shapes.add_shape(shape, I(x), I(y), I(w), I(h))
    if fill is None:
        s.fill.background()
    else:
        s.fill.solid()
        s.fill.fore_color.theme_color = fill
    if line is None:
        s.line.fill.background()
    else:
        s.line.color.theme_color = line
        s.line.width = Pt(1.5)
        if dash:
            s.line.dash_style = MSO_LINE.DASH
    s.shadow.inherit = False
    if shape == MSO_SHAPE.ROUNDED_RECTANGLE:
        s.adjustments[0] = radius
    return s


def dot(slide, x, y, d, color):
    s = slide.shapes.add_shape(MSO_SHAPE.OVAL, I(x), I(y), I(d), I(d))
    s.fill.solid()
    s.fill.fore_color.theme_color = color
    s.line.fill.background()
    s.shadow.inherit = False
    return s


def arrow(slide, x, y, w=0.42, h=0.34, color=A2):
    s = slide.shapes.add_shape(MSO_SHAPE.RIGHT_ARROW, I(x), I(y), I(w), I(h))
    s.fill.solid()
    s.fill.fore_color.theme_color = color
    s.line.fill.background()
    s.shadow.inherit = False
    return s


def page(slide, title, number, footer, notes, section=None, dark=False):
    text(slide, 0.6, 0.42, 12.13, 1.05, title, size=30, bold=True, color=BG1 if dark else TX1, name="제목")
    if section:
        text(slide, 7.73, 0.12, 5.0, 0.3, section, size=12, bold=True, color=A4 if dark else A1, align=PP_ALIGN.RIGHT, name="구간")
    if footer:
        text(slide, 0.6, 6.9, 11.35, 0.36, footer, size=12, color=TX2, name="출처 줄")
    if number:
        text(slide, 12.13, 6.9, 0.6, 0.36, str(number), size=12, color=A2, align=PP_ALIGN.RIGHT, name="장 번호")
    slide.notes_slide.notes_text_frame.text = notes


def picture(slide, path, x, y, w, h, border=True):
    iw, ih = Image.open(path).size
    sc = min(w / iw, h / ih)
    pw, ph = iw * sc, ih * sc
    p = slide.shapes.add_picture(path, I(x + (w - pw) / 2), I(y), I(pw), I(ph))
    if border:
        p.line.color.theme_color = A2
        p.line.width = Pt(0.75)
    return p, pw, ph


def table(slide, x, y, widths, rows, header=None, size=13, row_h=0.5, head_h=0.42, first_bold=True, fill_rows=None, cell_color=None):
    """rows: list of lists; a cell may be (text, {"color":..., "bold":..., "size":...}). Multi-line text with \n."""
    n = len(rows) + (1 if header else 0)
    gt = slide.shapes.add_table(n, len(widths), I(x), I(y), I(sum(widths)), I((head_h if header else 0) + row_h * len(rows)))
    tb = gt.table
    tb.first_row = bool(header)
    tb.horz_banding = False
    for ci, cw in enumerate(widths):
        tb.columns[ci].width = I(cw)

    def fill(c, val, sz, bd, col, bg):
        c.fill.solid()
        c.fill.fore_color.theme_color = bg
        c.margin_left = c.margin_right = I(0.1)
        c.margin_top = c.margin_bottom = I(0.04)
        c.vertical_anchor = MSO_ANCHOR.MIDDLE
        c.text_frame.word_wrap = True
        c.text_frame.text = val
        for p in c.text_frame.paragraphs:
            for r in p.runs:
                r.font.size = Pt(sz)
                r.font.bold = bd
                r.font.color.theme_color = col

    r0 = 0
    if header:
        tb.rows[0].height = I(head_h)
        for ci, h in enumerate(header):
            fill(tb.cell(0, ci), h, size, True, BG1, TX1)
        r0 = 1
    for ri, row in enumerate(rows):
        tb.rows[r0 + ri].height = I(row_h)
        bg = (fill_rows or {}).get(ri, BG2 if ri % 2 == 0 else BG1)
        for ci, val in enumerate(row):
            v, o = val if isinstance(val, tuple) else (val, {})
            fill(tb.cell(r0 + ri, ci), v, o.get("size", size), o.get("bold", first_bold and ci == 0), o.get("color", TX1 if ci == 0 else TX2), o.get("bg", bg))
    return tb


def band(slide, x, y, w, h=0.42, pre_frac=0.82, dark=False, labels=True):
    pre_w = w * pre_frac
    tints, hue = ([-0.62, -0.56, -0.50, -0.44, -0.37, -0.30, -0.22, -0.14, -0.07, 0.0], A4) if dark else ([0.86, 0.80, 0.74, 0.66, 0.58, 0.50, 0.40, 0.30, 0.18, 0.0], A1)
    bw = pre_w / 10
    for i in range(10):
        b = slide.shapes.add_shape(MSO_SHAPE.RECTANGLE, I(x + i * bw + 0.02), I(y), I(bw - 0.04), I(h))
        b.fill.solid()
        b.fill.fore_color.theme_color = hue
        b.fill.fore_color.brightness = tints[i]
        b.line.fill.background()
        b.shadow.inherit = False
    post = slide.shapes.add_shape(MSO_SHAPE.RECTANGLE, I(x + pre_w + 0.12), I(y), I(w - pre_w - 0.12), I(h))
    post.fill.solid()
    post.fill.fore_color.theme_color = hue
    post.line.fill.background()
    post.shadow.inherit = False
    dot(slide, x + pre_w + 0.06 - 0.13, y + h / 2 - 0.13, 0.26, BG1 if dark else TX1)
    if labels:
        c = BG1 if dark else TX1
        text(slide, x, y + h + 0.1, 2.0, 0.4, "5분 전", size=15, color=c)
        text(slide, x + pre_w - 0.94, y - 0.48, 2.0, 0.4, "사고", size=15, bold=True, color=c, align=PP_ALIGN.CENTER)
        text(slide, x + w - 2.0, y + h + 0.1, 2.0, 0.4, "30초 뒤", size=15, color=c, align=PP_ALIGN.RIGHT)


def set_run(slide, old_text, new_text):
    for sh in slide.shapes:
        if sh.has_text_frame:
            for p in sh.text_frame.paragraphs:
                for r in p.runs:
                    if r.text == old_text:
                        r.text = new_text
                        return True
    return False


SEC = {"intro": "소개", "a1": "장점 ① — LLM · Claude Code 와 무엇이 다른가", "a2": "장점 ② — 그렇게 만든 실험 · 알고리즘 · 신뢰도",
       "surprise": "예상과 달랐던 점", "grow": "발전 가능성", "end": "결론"}
S = {}
n = 2   # slide number counter: 1 = cover, 2 = video


def new_slide(dark=False):
    global n
    n += 1
    return prs.slides.add_slide(DARK if dark else CONTENT), n


# ============================== 소개 ==============================
s, k = new_slide()
page(s, "사고가 끝나면 PC 에 남는 것이 없다 — 그래서 앞 5분을 남긴다", k,
     "브라우저 16건: 웹 사례 연구(12/3) · 증상만 AI: G-12(12/9, 개발용) · 상시 부담: 10월 판 0.13% · 11월 판 0.26~0.31%(PC 1대)",
     "[목표 시간] 40초\n\n영상에서 보신 것처럼, 프로그램이 꺼지거나 느려진 뒤에 원인을 찾으려면 그 순간의 기록이 있어야 합니다. 그런데 Windows 는 느려짐과 멈춤을 기록하지 않고, "
     "브라우저 탭이 죽은 16건에서도 그 브라우저를 가리키는 이벤트는 하나도 없었습니다. 사용자는 범인 이름을 모르고, 증상만 들은 AI 는 가장 강한 모델도 원인을 말하지 못했습니다. "
     "그래서 늘 메모리에만 5분을 기록하다가 사고 때 그 구간만 남기는 블랙박스를 만들었습니다.", SEC["intro"])
cl = s.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGULAR_CALLOUT, I(0.9), I(1.75), I(4.2), I(1.1))
cl.fill.solid()
cl.fill.fore_color.theme_color = BG1
cl.line.color.theme_color = TX1
cl.line.width = Pt(2)
cl.shadow.inherit = False
cl.text_frame.text = "갑자기 꺼졌어요"
cl.text_frame.paragraphs[0].alignment = PP_ALIGN.CENTER
cl.text_frame.paragraphs[0].runs[0].font.size = Pt(28)
cl.text_frame.paragraphs[0].runs[0].font.color.theme_color = TX1
text(s, 2.4, 3.0, 1.4, 1.3, "?", size=80, bold=True, color=A2, align=PP_ALIGN.CENTER)
band(s, 6.3, 2.45, 6.4, h=0.48)
text(s, 6.3, 3.5, 6.4, 0.5, "늘 메모리에만 기록하다가, 사고 때 이 구간만 남긴다", size=17, color=TX2, align=PP_ALIGN.CENTER)
box(s, 0.6, 4.5, 12.13, 2.1)
text(s, 0.9, 4.68, 11.6, 1.8, [
    [("Windows 는 느려짐 · 멈춤을 기록하지 않는다 ", {"bold": True, "color": TX1}), ("— 브라우저 탭이 죽은 16건 중 그 브라우저를 가리키는 이벤트 0", {})],
    [("사용자는 범인 이름을 모른다 ", {"bold": True, "color": TX1}), ("— 증상만 들은 AI 는 가장 강한 모델(Opus · Fable)도 32건 중 0", {})],
    [("블랙박스 ", {"bold": True, "color": A1}), ("— 상시 저부하로 메모리에 약 6분, 사고 때 앞 5분 · 뒤 30초만 디스크에(상시 CPU 1% 아래)", {})]],
    size=16, color=TX2, space=8)
S["problem"] = s

s, k = new_slide()
page(s, ["진단은 네 부분이다 —", "기록하고, 규칙으로 좁히고, AI 가 다시 보고, 고른 만큼만 고친다"], k,
     "엔진 계산 0.012초(사고 뒤 30초를 마저 기록한 다음) · 시험용 깨끗한 PC 8건(B-4) · 같은 시험용 49건의 원본 통째 비교(B-3)",
     "[목표 시간] 40초\n\n진단은 네 부분입니다. 수집기가 사고 앞 5분과 뒤 30초를 남기고, 규칙 엔진이 인터넷 없이 요금 0 으로 층 · 후보 · 점검 순서를 내고, "
     "AI 가 엔진이 정리한 기록과 진단을 다시 보고, 실행기가 사용자가 고른 수준까지만 고칩니다. 나눈 까닭은 아래 셋이고, 뒤의 실험에서 자세히 보여 드립니다.", SEC["intro"])
heads = [("수집기", ["상시 저부하", "메모리에 약 6분", "자동 표시 · 단축키", "사고 때 앞뒤만 저장"]),
         ("규칙 엔진", ["층 판정", "후보 · 점수 · 몫", "점검 순서(기대 비용)", "인터넷 없이 · 요금 0"]),
         ("AI (Claude)", ["엔진이 정리한 기록", "\"문제 없음\" 거르기", "쉬운 설명", "웹에서 고친 판"]),
         ("실행기", ["고른 수준까지만", "원복 지점 먼저", "다시 재고 확인", "나빠지면 되돌림"])]
bw, gap, y0 = 2.62, 0.55, 2.1
for i, (h, lines) in enumerate(heads):
    x = 0.6 + i * (bw + gap)
    box(s, x, y0, bw, 2.45, fill=A5 if i == 2 else BG2)
    text(s, x + 0.22, y0 + 0.2, bw - 0.4, 0.5, h, size=22, bold=True, color=A1 if i == 2 else TX1)
    text(s, x + 0.22, y0 + 0.8, bw - 0.3, 1.6, lines, size=14, color=TX2, space=2)
    if i < 3:
        arrow(s, x + bw + (gap - 0.4) / 2, y0 + 1.1, w=0.4, h=0.32, color=A1 if i == 1 else A2)
text(s, 0.6 + 2 * bw + gap - 0.95, y0 - 0.42, 2.6, 0.35, "AI 에 주는 것을 설계", size=14, bold=True, color=A1, align=PP_ALIGN.CENTER)
box(s, 0.6, 4.8, 12.13, 1.85)
text(s, 0.9, 4.92, 11.6, 1.6, [
    [("왜 나눴나  ", {"bold": True, "color": A1, "size": 17})],
    [("① 엔진은 싸고 빠르고, 같은 입력에 같은 답을 낸다 — 키 · 인터넷이 없어도 진단은 된다", {})],
    [("② 엔진은 문제가 없는 PC 에서도 누군가를 1순위로 낸다 — AI 가 깨끗한 PC 8건을 모두 \"문제 없음\"으로 거름", {})],
    [("③ AI 에 원본을 통째로 주면 비싸고 덜 맞는다 — 같은 49건에서 36 대 47, 요금 약 1/90", {})]],
    size=15, color=TX2, space=3)
S["structure"] = s

s, k = new_slide()
page(s, "화면: 검진 결과와 블랙박스 기록 — 원인 · 근거 · 지금 할 점검", k,
     "실험실 가상 PC 의 기록(Blender 실제 버그, 12/6)을 연 화면 · 발표 PC 에서 실시간으로 보여 줄 수 있다",
     "[목표 시간] 50초 — 실시간 시연으로 바꿔도 된다(발표 PC 에서 앱을 열고 같은 기록을 보이거나, 테스트컴 한 대를 가리킨다)\n\n"
     "왼쪽은 검진 결과입니다. 가장 의심되는 원인과 그 몫, 층별 상태, 후보 순위가 나오고, 오른쪽에는 지금 할 점검 하나와 '왜 이게 먼저예요?'가 나옵니다. "
     "사용자는 결과 버튼 하나만 누르면 다음 점검으로 넘어갑니다. 오른쪽은 블랙박스 기록입니다. 사고 앞 5분의 타임라인 위에 이벤트 · 프로그램 · DLL 이 보이고, 수집기를 켜고 끄고, 새 기록을 자동으로 검진할지 고릅니다.",
     SEC["intro"])
for i, (key, cap) in enumerate([("ui_main", ["검진 결과", "가장 의심되는 원인(몫) · 층별 상태(소프트웨어 · 드라이버 · 하드웨어) · 후보 순위", "지금 할 점검 1개 · \"왜 이게 먼저예요?\" · 결과 버튼 셋"]),
                                ("ui_bb", ["블랙박스 기록", "사고 앞 5분 · 뒤 30초 타임라인(이벤트 · 프로그램 · DLL) · 시간순 기록", "수집 시작 · 중지 · 새 기록 자동 검진 · 관리자가 아니면 빠지는 것 표시"])]):
    x = 0.6 + i * 6.18
    if IMG.get(key):
        _, pw, ph = picture(s, IMG[key], x, 1.65, 5.95, 3.6)
    text(s, x, 5.4, 5.95, 1.3, [[(cap[0], {"bold": True, "color": A1, "size": 16})], cap[1], cap[2]], size=13, color=TX2, space=2)
S["ui1"] = s

s, k = new_slide()
page(s, "AI 와 조치는 사용자가 고른다 — 보내기 전 확인 · 조치 수준", k,
     "AI 는 사용자의 키로만 부른다(기본 Haiku 5.5) · 키가 없어도 엔진의 진단은 그대로 쓸 수 있다",
     "[목표 시간] 40초\n\nAI 설명 창은 누를 때만 보냅니다. 보내기 전에 무엇을 몇 항목 보내는지, 예상 요금이 얼마인지 보여 주고, 사용자 폴더 경로의 이름은 가립니다. "
     "무엇을 하던 중이었는지 한 줄을 적으면 웹에서 그 버그의 고친 판까지 찾습니다. 조치는 '직접 할게요'와 '자동으로 해 주세요' 가운데 고르고, 수준 0 부터 4 까지 고른 만큼만 실행하며, 시험 실행으로 먼저 볼 수 있습니다. "
     "이렇게 기록 · 진단 · AI · 조치 · 시연 다섯 갈래의 기능을 사용자가 고르게 했습니다.", SEC["intro"])
if IMG.get("ui_ai"):
    _, pw, ph = picture(s, IMG["ui_ai"], 0.6, 1.6, 5.4, 4.15)
text(s, 0.6, 5.85, 5.4, 0.8, [[("AI 설명 — ", {"bold": True, "color": A1}), ("보낼 항목 · 토큰 · 예상 요금을 먼저 보이고 누를 때만 보낸다", {})]], size=13, color=TX2)
groups = [("기록", "수집 시작 · 중지 · 단축키 Ctrl+Shift+F12 · 자동 표시(크래시 · 응답 없음 · 브라우저 보고서 · 종료 코드 · 블루스크린 뒤) · 새 기록 자동 검진"),
          ("진단", "층 · 후보 · 근거 · 점검 순서 · \"왜 이게 먼저예요?\" · 점검 결과로 확률 갱신 · 해결책 적용 뒤 재발 확인"),
          ("AI", "키 등록 · 연결 확인 · 모델 선택 · 보내기 전 확인 · 원본 골라 읽기 · \"무엇을 하던 중\" 한 줄 · 알려진 해결책 찾기(웹)"),
          ("조치", "점검 방식 직접 · 자동 · 수준 0~4 · 시험 실행 · 원인 추적 · 조치 창 · 원복 지점 · 지금 되돌리기 · 조치 기록 폴더"),
          ("시연", "문제 일으키기 메뉴 · 테스트컴 스테이션 8종 · 추적 화면 · 일시정지(F8) · 한 단계(F9) · 바퀴 기록")]
for i, (h, t) in enumerate(groups):
    yy = 1.6 + i * 1.0
    box(s, 6.3, yy, 6.43, 0.9, fill=A5 if h in ("AI", "조치") else BG2)
    text(s, 6.5, yy + 0.08, 1.0, 0.75, h, size=17, bold=True, color=A1, anchor=MSO_ANCHOR.MIDDLE)
    text(s, 7.45, yy + 0.08, 5.15, 0.75, t, size=12, color=TX1, anchor=MSO_ANCHOR.MIDDLE)
S["ui2"] = s

s, k = new_slide()
page(s, "테스트컴이 지금 하는 일 — 실제 Godot 버그 한 바퀴", k,
     "12/9 발표 PC 에서 묶음 2026.12.09.6 으로 돈 한 바퀴(2분 15초 · AI 0.098달러) · 테스트컴 10대에서 8종이 사람 없이 되풀이",
     "[목표 시간] 30초 — 테스트컴을 가리킨다(실시간)\n\n지금 저 테스트컴들에서 실제 프로그램의 사고가 사람 없이 되풀이되고 있습니다. 화면은 Godot 한 바퀴입니다. "
     "실제 Godot 4.3 이 그림을 가져오다 꺼지고, 수집기가 Windows 오류 기록을 받아 스스로 표시하고, 엔진이 Godot 자체를 1순위로 냈습니다. "
     "AI 가 같은 기록을 다시 보고 웹에서 이슈 페이지 두 쪽을 읽어 고친 판 4.5-dev4 를 찾았고 — 시연 묶음의 4.5 와 다르다는 것까지 적습니다. "
     "원복 지점을 먼저 적고 고친 판으로 올려 다시 실행하니 꺼지지 않았고, 원래대로 되돌렸습니다. 업데이트는 시연용 표시만 바꾼다고 화면에 적혀 있습니다.", SEC["intro"])
if IMG.get("trace"):
    _, pw, ph = picture(s, IMG["trace"], 0.6, 1.6, 7.9, 4.95)
steps = [("① 문제", "실제 Godot 4.3 이 그림을 가져오다 꺼짐(0xC0000005)"), ("② 탐지", "Windows 오류 기록을 수집기가 받아 스스로 저장"),
         ("③ 진단", "엔진 1순위 Godot 56% · 근거 · 인터넷 없이"), ("③+ AI · 웹", "같은 기록을 다시 보고 이슈 페이지 2쪽 → 고친 판 4.5-dev4"),
         ("④ 조치", "원복 지점 먼저 → 4.3 → 4.5(시연용 표시)"), ("⑤ 해결", "같은 작업 다시 — 20초 동안 꺼지지 않음"), ("⑥ 원복", "처음 상태로 되돌리고 다음 바퀴")]
for i, (h, d) in enumerate(steps):
    yy = 1.6 + i * 0.7
    text(s, 8.75, yy, 3.98, 0.7, [[(h, {"bold": True, "color": A1, "size": 14})], d], size=12, color=TX2)
S["trace"] = s

# ============================== 장점 ① ==============================
s, k = new_slide()
page(s, "일반 사용자에게 어려운 곳에서 갈린다", k,
     "같은 사고 36건(개발용 · 12/6 · 실험실 가상 PC, Sonnet 끼리) — A-4 · A-5 · D-1 · D-4 · D-5. 사용자가 한 일은 단계를 센 것(사용성 평가 아님)",
     "[목표 시간] 50초\n\n일반 사용자가 어려워하는 곳 여섯 가지를 견줬습니다. 첫째, 느려짐의 범인은 사용자가 쓰던 프로그램이 아니라 이름을 댈 수 없습니다 — 기록이 남지 않는 사고에서 Claude Code 는 21건 중 0 이었습니다. "
     "둘째, 사람은 사고가 끝난 뒤에 묻습니다 — 느린 중에 물으면 Claude Code 도 6건을 모두 맞혔지만, 끝난 뒤에는 9건 중 0 이었습니다. 능력이 아니라 시점의 문제이고, 그래서 미리 기록합니다. "
     "셋째, 터미널을 열고 명령을 평균 3.7번 승인해야 했습니다. 넷째, 요금은 약 3원 대 약 150원입니다. 다섯째, 명령 결과의 절반에 사용자 폴더 경로가 그대로 들어갔습니다. 여섯째, 무엇을 고칠지 판단하는 일입니다.",
     SEC["a1"])
rows = [["범인 이름을 모른다\n(느려짐 · 배경 프로그램)", "증상만 AI 0/36 · Claude Code: 기록이 남지 않는 사고 0/21\n(쓰던 프로그램 이름을 말해도 느려짐엔 댈 이름이 없다)", ("사고 앞 5분의 자원 요약으로 20/21(Sonnet) · 21/21(Haiku)", {"color": A1, "bold": True})],
        ["사고가 끝난 뒤에야 묻는다", "Claude Code: 끝난 뒤 0/9 · 느린 중에 물으면 6/6", ("기록이 남아 끝난 뒤에도 6/6", {"color": A1, "bold": True})],
        ["터미널 · 명령 승인", "설치 · 로그인 · 조사 한 번에 명령 평균 3.7번 승인", ("단축키 1번 · 꺼짐 · 멈춤은 스스로 표시", {"color": A1, "bold": True})],
        ["비용", "답 하나 0.106달러(Sonnet, 약 150원)", ("약 0.002달러(Haiku, 약 3원) · 엔진까지는 0원", {"color": A1, "bold": True})],
        ["개인정보", "명령 결과 112번 중 57번에 사용자 폴더 경로", ("보내기 전 내용 · 요금을 보여 주고 사용자 이름을 가림", {"color": A1, "bold": True})],
        ["고치는 일", "무엇을 바꿀지 사람이 판단", ("고른 수준까지 · 원복 지점 먼저 · 나빠지면 되돌림", {"color": A1, "bold": True})]]
table(s, 0.6, 1.6, [3.0, 4.75, 4.38], rows, header=["어려운 곳", "증상만 들은 AI · PC 에 깔린 Claude Code", "제품"], size=13, row_h=0.78)
S["hard"] = s

s, k = new_slide()
page(s, ["LLM 에 로그를 통째로 주면?", "같은 사고 49건에서 36 대 47, 요금은 1/90"], k,
     "시험용(12/4 동결 · 사전 등록한 비교 C2) · Haiku · 원본이 입력 한도를 넘은 6건은 보내지 못해 49건 · 정확 McNemar p ≈ 0.001",
     "[목표 시간] 40초\n\nLLM 에 기록을 통째로 주면 어떨까요. 동결한 시험용에서 미리 정한 비교입니다. 원본 기록을 통째로 준 AI 는 같은 49건에서 36, 엔진이 정리한 기록을 준 제품은 47 이었고, "
     "원본 쪽만 맞힌 사례는 하나도 없었습니다. 요금은 답 하나에 0.184달러 대 0.002달러, 약 1/90 입니다. 원본은 요약의 31~105배 토큰이고 6건은 입력 한도를 넘어 보내지도 못했습니다. "
     "원본을 손실 없이 짧게 적어 줘도 42 였습니다 — 길이보다 무엇을 고르느냐가 문제였습니다. 다만 요약만 준 AI 도 47 이라, 이 차이는 엔진이 아니라 정리의 몫입니다.", SEC["a1"])
for i, (big, col, lab, sub) in enumerate([("36", A2, "원본 통째", "기록 전부를 그대로"), ("47", A1, "정리한 기록", "요약 + 엔진의 진단(제품)"), ("1/90", A1, "답 하나의 요금", "0.184 → 0.002달러")]):
    x = 0.6 + i * 4.1
    text(s, x, 1.55, 3.9, 1.35, big, size=80, bold=True, color=col)
    text(s, x, 2.95, 3.9, 0.4, lab, size=18, bold=True)
    text(s, x, 3.38, 3.9, 0.4, sub, size=14, color=TX2)
box(s, 0.6, 4.0, 12.13, 2.6)
text(s, 0.9, 4.15, 11.6, 2.4, [
    "• 원본 통째는 요약의 31~105배 토큰 — 6건은 입력 한도를 넘어 보내지도 못했다",
    "• 정리한 기록: 엔진이 고른 증거 평균 약 1만 4천 자(1만 3천 토큰)를 한 번에",
    "• 원본 쪽만 맞힌 사례 0 · 제품 쪽만 맞힌 사례 11",
    "• 원본을 손실 없이 짧게 적어도(사후 A2c) 42/49 · 요금 약 25배 — 길이보다 \"무엇을 고르느냐\"",
    [("• 단서: 요약만 준 AI 도 47 — 이 차이는 엔진이 아니라 정리(요약)의 몫", {"color": A3})]], size=15, color=TX2, space=3)
S["raw"] = s

# ============================== 장점 ② ==============================
s, k = new_slide()
page(s, "실험: 6,946번 호출 · 5,437개 답 — 무엇을 바꿔 가며 쟀나", k,
     "같은 사례 · 같은 채점 코드(1순위 · 틀린 지목 · 판단 보류 · 인용한 증거) · 장부 202.14달러(12/9 03시) · 시험용을 다시 읽은 기록은 부록 4",
     "[목표 시간] 40초\n\n11월 12일부터 12월 9일까지 유료 API 를 6,946번 불렀고, 실행 309개에서 5,437개의 답을 코드로 채점했습니다. 무엇을 AI 에 주는지, 어느 모델인지, 지시문 · 요약 · 엔진의 판, 웹 찾기를 바꿔 가며 쟀습니다. "
     "고치면서 보는 개발용과, 동결한 뒤 미리 정한 방법으로 한 번 잰 시험용 66건을 나눴습니다. 성능이라고 부르는 숫자는 시험용뿐입니다.", SEC["a2"])
for i, (num, lab) in enumerate([("6,946", "유료 호출"), ("309", "실행"), ("5,437", "채점한 답")]):
    x = 0.6 + i * 3.1
    text(s, x, 1.45, 3.0, 0.95, num, size=54, bold=True, color=A1)
    text(s, x, 2.35, 3.0, 0.4, lab, size=16, color=TX2)
text(s, 9.9, 1.75, 2.83, 0.9, ["11/12 ~ 12/9", "장부 202.14달러"], size=15, color=TX2, align=PP_ALIGN.RIGHT)
table(s, 0.6, 2.95, [2.4, 9.73], [["AI 에 주는 것", "증상만 → 원본 통째 → 요약 → 요약 + 엔진 진단(제품) → + 원본 골라 읽기 · 실제 Claude Code"],
                                  ["모델", "Haiku 5.5 · Sonnet 5.5 · Opus 5.5 · Fable 5.2"], ["지시문", "p1 → p7"],
                                  ["요약의 판", "b1 → b4 (대기 사슬 · 보고서 유형 칸)"], ["엔진의 판", "10/29 → 11/14 → 11/16 → 12/4 동결 → 12/6 → 12/9"],
                                  ["웹 찾기", "기억만 → 검색 → + 판 · 사용자 한 줄 → + 페이지 읽기"]], size=14, row_h=0.4)
for i, (h, sub, fill, fc) in enumerate([("개발용 247건", "고치며 본다", BG2, TX1), ("시험용 66건", "사전 등록 한 번", A1, BG1), ("사후", "성능이라 부르지 않음", BG2, TX1)]):
    x = 0.6 + i * 4.11
    box(s, x, 5.6, 3.91, 1.0, fill=fill)
    text(s, x + 0.25, 5.6, 3.5, 1.0, [[(h + "  ", {"bold": True, "size": 18}), (sub, {"size": 16})]], color=fc, anchor=MSO_ANCHOR.MIDDLE)
S["exp"] = s

s, k = new_slide()
page(s, "AI 에 다 맡기면? — 실험으로 역할을 나눴다", k,
     "제안서(9/10) · 멘토링 보고서(9/27) · 중간발표(10/16) · docs/evaluation-design-v3.md(시범 11/13 · 개발용 11/14 · 시험용 12/4) · 진행발표 피드백(11/26)",
     "[목표 시간] 60초\n\n처음 제안서는 외부 AI 를 그대로 붙이지 않고 직접 만든 알고리즘으로 진단하는 설계였습니다. 9월 멘토링에서 LLM 에이전트와 결합하라는 권고를 받아, 추론은 엔진이 하고 설명은 LLM 이 하도록 나눴습니다. "
     "그 뒤로 'AI 에 다 맡기면 되지 않나'는 매번 비교 대상으로 쟀습니다. 11월 시범에서 증상만 준 AI 는 0, 원본을 통째로 주면 요금이 22~115배였고, 요약과 엔진의 진단을 함께 주자 맞혔습니다. "
     "개발용 36건에서는 1순위는 AI 없이도 끝나고 AI 의 몫은 '문제 없음' 거르기와 설명이라는 것을 봤습니다. 진행발표에서 교수님이 물으신 질문에는 대체가 아니라 분담이라고 답했고, "
     "12월 4일 동결한 시험용에서 원본 통째 36 대 정리한 기록 47 로 분담을 확정했습니다. 그 뒤 AI 가 엔진의 옳은 진단을 뒤집던 것을 찾아, 엔진이 읽은 칸을 AI 에도 주게 고쳤습니다.",
     SEC["a2"])
rows = [["9/10 제안서", "외부 AI 의 단순 결합이 아니라 직접 만든 진단 알고리즘", "규칙 엔진(층 판정 · 후보 · 점검 순서)"],
        ["9/27 멘토링", "\"LLM 에이전트 결합을 권장\"", "분담: 추론은 엔진, 설명 · 조율은 LLM"],
        ["11/13 시범", "같은 사고에 AI 입력 넷: 증상만 · 원본 통째 · 요약 · 요약 + 엔진", "증상만 0/4 · 원본 통째는 요금 22~115배 · 요약 + 엔진 11/12(Haiku)"],
        ["11/14 개발용 36건", "엔진만 vs 엔진 + AI", "1순위는 AI 없이도 끝남 → AI 의 몫은 \"문제 없음\" 거르기 · 설명"],
        ["11/20 진행발표", "질문: \"AI 에게 물으면 되지 않나?\"", "대체가 아니라 분담 — 키 없이도 동작 · 같은 입력에 같은 답 · 조치의 경계를 모델에 맡기지 않음"],
        ["12/4 시험용(동결)", "원본 통째 vs 정리한 기록 — 사전 등록", ("36 대 47 · 요금 1/90 → 분담 확정", {"color": A1, "bold": True})],
        ["12/4 ~ 12/5", "AI 가 엔진의 옳은 진단을 뒤집음(Haiku 2/21)", "엔진이 읽은 칸을 AI 에도 → 24/24 · AI 가 원본을 골라 읽게"]]
table(s, 0.6, 1.6, [2.1, 4.6, 5.43], rows, header=["언제", "무엇을 했나", "결과 · 결정"], size=13, row_h=0.62)
S["history"] = s

s, k = new_slide()
page(s, ["엔진은 세 번 계산한다 —", "어느 층인가 · 누가 범인인가 · 무엇부터 확인하나"], k,
     "규칙의 숫자는 대부분 규칙 파일에(점검 29 · 조치 39 · 해결책 37 — 자원 기준값 일부는 코드에) · 숫자마다 근거 문서 · 점검 비용과 120분은 팀 추정치",
     "[목표 시간] 50초\n\n엔진은 세 번 계산합니다. 층 판정은 신호마다 가중치를 더해 정규화합니다. 후보는 로드된 모듈 · 드라이버 · 백신 · 변경 이력 · 오류 모듈 · 자원 사용 · 대기 사슬에서 만들고, "
     "점수는 사전 비중 · 시간 상관 · 공존 · 사례 · 직접 근거의 합에 층과 국소성을 곱해 후보끼리의 몫으로 바꿉니다. 점검 순서는 점검마다 기대 비용 — 점검 비용 더하기 못 찾을 확률 곱하기 120분 — 이 가장 작은 것부터 고르고, 결과가 오면 베이즈로 확률을 고칩니다. "
     "다음 장에 각 항의 값이 어디서 왔는지 적었습니다.", SEC["a2"])
pw, pg = 3.85, 0.29
for i, ttl in enumerate(["① 어느 층인가", "② 누가 범인인가", "③ 무엇부터 확인하나"]):
    x = 0.6 + i * (pw + pg)
    box(s, x, 1.75, pw, 4.55)
    text(s, x + 0.3, 1.95, pw - 0.6, 0.5, ttl, size=22, bold=True)
for j, (lab, frac, c) in enumerate([("소프트웨어", 0.85, A1), ("드라이버", 0.35, A2), ("하드웨어", 0.18, A2)]):
    yy = 2.85 + j * 0.85
    text(s, 0.9, yy, 1.4, 0.45, lab, size=15, color=TX2, anchor=MSO_ANCHOR.MIDDLE)
    box(s, 2.3, yy + 0.05, 1.85 * frac, 0.36, fill=c, shape=MSO_SHAPE.RECTANGLE)
text(s, 0.9, 5.45, pw - 0.6, 0.6, "신호마다 가중치 → 정규화", size=15, color=TX2)
x = 0.6 + pw + pg
text(s, x + 0.3, 2.75, pw - 0.6, 1.6, ["점수 =", "(사전 + 시간 상관 + 공존", "+ 사례 + 직접 근거)", "× 층 × 국소성"], size=16, space=2)
text(s, x + 0.3, 4.6, pw - 0.6, 0.6, "몫 = 점수 ÷ 합", size=24, bold=True, color=A1)
text(s, x + 0.3, 5.45, pw - 0.6, 0.6, "후보끼리 나눈 몫 — 확률 아님", size=15, color=TX2)
x = 0.6 + 2 * (pw + pg)
text(s, x + 0.3, 2.75, pw - 0.6, 1.4, ["기대 비용 =", "점검 비용", "+ 못 찾을 확률 × 120분"], size=16, space=2)
text(s, x + 0.3, 4.6, pw - 0.6, 0.6, "가장 작은 것부터", size=24, bold=True, color=A1)
text(s, x + 0.3, 5.45, pw - 0.6, 0.6, "결과가 오면 베이즈로 갱신", size=15, color=TX2)
S["engine"] = s

s, k = new_slide()
page(s, ["AI 가 틀리던 곳을 하나씩 고쳤다 —", "모델이 아니라 입력을 고쳐서(개발용)"], k,
     "시험용에서 확인한 것은 G-2 하나 — 나머지는 개발용에서 고친 폭 · G-10 의 한 줄을 정답 모르는 팀원이 쓰면 3/14 · 자세히 쓰면 9/14",
     "[목표 시간] 50초\n\n데이터를 보고 AI 가 틀리던 곳을 하나씩 고쳤습니다. 기다리다 멈춘 사고에서 세 모델이 모두 피해자를 지목했는데, 기록에 '누구를 기다리는가'가 없었습니다. 수집기가 대기 사슬을 읽게 하자 30번 모두 맞혔습니다. "
     "설정을 바꾸는 조치에 되돌리는 법이 없던 것은 사람 채점 메모를 보고 지시문으로 고쳤습니다. 고친 판 찾기는 사용자의 한 줄이 열쇠였는데, 정답을 모르는 팀원이 짧게 쓰면 14번 중 3번이라 그 한 줄을 구체적으로 받는 것이 다음 일입니다. "
     "모델을 바꾼 것이 아니라 입력을 고친 것이고, 줄마다 사례 수를 적었습니다.", SEC["a2"])
data = [("G-1", "증상만으로는 원인을 못 말함", "요약 + 엔진 진단", "0/4 → 11/12", "시범 4건 × 3회"),
        ("G-2", "원본 통째는 비싸고 덜 맞음", "요약(압축)", "36 → 47", "시험용 49건 · 사전 등록 · 1/90"),
        ("G-4", "기다리다 멈춤에서 피해자 지목", "대기 사슬 칸(b4)", "0/30 → 30/30", "개발용 5건 × 세 모델"),
        ("G-8", "조치에 되돌리는 법이 없음", "지시문 p7", "49% → 98%", "개발용 61건 · 범인 49/49 그대로"),
        ("G-10", "어느 판에서 고쳐졌는지 모름", "판 + 사용자 한 줄", "0/21 → 12/21", "개발용 7종 × 3 · 한 줄은 상한")]
rows = [[(a, {"bold": True, "color": TX1}), (b, {"color": TX1}), c, (d, {"size": 22, "bold": True, "color": A1}), (e, {"size": 12})] for a, b, c, d, e in data]
table(s, 0.6, 1.75, [0.75, 3.45, 2.6, 2.45, 2.88], rows, header=["", "계기 — 틀린 것", "바꾼 것", "전 → 후", "사례"], size=15, row_h=0.83, head_h=0.55, fill_rows={1: A5})
S["mech"] = s

s, k = new_slide()
page(s, "엔진은 틀릴 때마다 고쳤고, 잃은 사례는 없다", k,
     "왼쪽 = 시험용 55건(앞의 판들은 시험용 결과를 보지 않고 만듦) · 오른쪽 = 개발용(11/17 은 실제 참여자 PC — 정답 없음)",
     "[목표 시간] 40초\n\n엔진의 옛 판들을 같은 시험용 55건에 다시 돌렸습니다. 23, 45, 51, 53 으로 올랐고 판이 바뀌며 잃은 사례는 없습니다. 가장 큰 계단은 사고 직전 구간의 CPU · 메모리 · 디스크 요약을 읽는 규칙입니다. "
     "'CPU 를 가장 많이 쓴 프로그램'이라는 단순 규칙은 같은 55건에서 13 입니다. 틀린 것은 모두 범인이 후보 목록에 없는 경우였고, 후보 수는 22개에서 7개로 줄었습니다. 고칠 때마다 개발용 247건으로 회귀를 돌립니다.", SEC["a2"])
cd = CategoryChartData()
cd.categories = ["10/29", "11/14", "11/16", "12/4"]
cd.add_series("범인을 1순위로", (23, 45, 51, 53))
gf = s.shapes.add_chart(XL_CHART_TYPE.LINE_MARKERS, I(0.6), I(1.95), I(6.2), I(3.55), cd)
ch = gf.chart
ch.has_legend = False
ch.has_title = False
ch.font.size = Pt(14)
pl = ch.plots[0]
pl.has_data_labels = True
dl = pl.data_labels
dl.position = XL_LABEL_POSITION.ABOVE
dl.font.size = Pt(22)
dl.font.bold = True
dl.font.color.theme_color = TX1
dl.number_format = "0"
dl.number_format_is_linked = False
se = pl.series[0]
se.smooth = False
se.format.line.color.theme_color = A1
se.format.line.width = Pt(3.5)
se.marker.style = XL_MARKER_STYLE.CIRCLE
se.marker.size = 11
se.marker.format.fill.solid()
se.marker.format.fill.fore_color.theme_color = A1
se.marker.format.line.color.theme_color = A1
va = ch.value_axis
va.minimum_scale, va.maximum_scale, va.major_unit = 0, 65, 20
va.has_major_gridlines = True
va.major_gridlines.format.line.color.rgb = GRID
va.tick_labels.font.size = Pt(12)
va.tick_labels.font.color.theme_color = A2
va.format.line.fill.background()
ch.category_axis.tick_labels.font.size = Pt(15)
ch.category_axis.tick_labels.font.color.theme_color = TX2
ch.category_axis.format.line.color.rgb = GRID
text(s, 0.6, 1.55, 6.2, 0.4, "엔진만 · 시험용 55건 중 범인을 1순위로", size=15, bold=True, color=TX2)
text(s, 0.6, 5.55, 6.2, 1.1, ["+22 사고 직전 자원 요약 · +6 기록 없이 꺼진 프로그램", "+2 이른 표시 · 늦은 멈춤 · 틀린 것은 모두 \"후보에 없음\"",
                              [("12/9 발표 판도 53 · ", {"color": A1, "bold": True}), ("CPU 1위 규칙은 13", {"bold": True})]], size=13, color=TX2, space=3)
tl = 7.35
ln = s.shapes.add_shape(MSO_SHAPE.RECTANGLE, I(tl + 0.11), I(1.85), I(0.04), I(3.75))
ln.fill.solid()
ln.fill.fore_color.theme_color = A2
ln.line.fill.background()
ln.shadow.inherit = False
for i, (h, d) in enumerate([("11/17 · 참여자 기록", "안티치트 1순위 50/56 → 꺼진 프로그램 56/56"), ("12/3 · 탭 24개", "Defender 1순위 → Chrome 61%"), ("12/6 · 빠른 디스크", "Defender 46% → 그 프로그램 37%")]):
    yy = 1.8 + i * 1.25
    dot(s, tl, yy + 0.08, 0.26, A1)
    text(s, tl + 0.5, yy, 4.9, 0.4, h, size=17, bold=True)
    text(s, tl + 0.5, yy + 0.45, 4.9, 0.5, d, size=15, color=TX2)
box(s, tl, 5.6, 5.38, 0.85, fill=A5)
text(s, tl + 0.25, 5.6, 5.0, 0.85, "고칠 때마다 개발용 247건 회귀 — 바뀐 순위 0", size=16, bold=True, color=A1, anchor=MSO_ANCHOR.MIDDLE)
S["evolve"] = s

s, k = new_slide()
page(s, "시험용: 범인 있는 55건 중 53 — 틀린 곳은 처음 보는 종류", k,
     "시험용(12/4 동결 · 사전 등록) · 53/55 의 95% 구간 88~99% · 3회 반복은 같은 답 · 틀린 지목 9/198(Haiku) · 증상만 준 AI 0(385번)",
     "[목표 시간] 40초\n\n동결한 시험용 66건의 결과입니다. 범인이 있는 55건 중 엔진만으로 53, 엔진의 진단 없이 요약만 준 AI 도 53, 제품도 세 모델 모두 53 입니다. "
     "단순한 'CPU 1위' 규칙은 13 이고, 깨끗한 PC 8건은 엔진이 늘 누군가를 지목했지만 AI 단계가 모두 '문제 없음'으로 걸렀습니다. "
     "시험용을 만들 때 미리 나눠 둔 묶음으로 보면 주입한 고장 42/42, 실제 프로그램 버그 11/11 이고, 틀린 곳은 모두 개발 때 보지 못한 Windows 자체 작업이었습니다 — 처음 보는 종류에서는 근거가 적다고 먼저 말씀드립니다.",
     SEC["a2"])
for i, (big, col, lab, sub) in enumerate([("53/55", A1, "엔진만 · 요약만 · 제품(세 모델)", "95% 구간 88~99%"), ("13/55", A2, "단순 규칙: 사고 직전 CPU 1위", "엔진만 맞힌 41 · 규칙만 맞힌 1"),
                                           ("8/8", A1, "깨끗한 PC — AI 가 \"문제 없음\"", "엔진만이면 8건 모두 누군가를 지목")]):
    x = 0.6 + i * 4.1
    text(s, x, 1.6, 3.95, 1.3, big, size=72, bold=True, color=col)
    text(s, x, 2.95, 3.95, 0.45, lab, size=16, bold=True)
    text(s, x, 3.4, 3.95, 0.45, sub, size=14, color=TX2)
box(s, 0.6, 4.45, 12.13, 1.85)
text(s, 0.9, 4.6, 11.0, 0.4, "시험용을 만든 계획별 — 미리 적어 둔 나눔(B-8)", size=15, bold=True, color=TX2)
for i, (lab, val, col) in enumerate([("주입한 고장", "42/42", A1), ("실제 프로그램 버그", "11/11", A1), ("Windows 자체 작업", "0/2", A3)]):
    text(s, 0.9 + i * 3.95, 5.15, 3.8, 0.8, [[(val + "  ", {"bold": True, "size": 30, "color": col}), (lab, {"size": 17})]], anchor=MSO_ANCHOR.MIDDLE)
S["test"] = s

s, k = new_slide()
page(s, "신뢰도를 어떻게 확보했나", k,
     "docs/evaluation-design-v3.md(사전 등록 11/12 · 동결 12/4 · 변경 기록) · eval/test_report.py · eval/regrade.py · 사람 채점 eval/human(팀원 셋)",
     "[목표 시간] 40초\n\n숫자를 믿을 수 있게 여덟 가지를 지켰습니다. 방법과 비교를 먼저 적고 결과가 반대로 나와도 그대로 보고하기로 했고, 시험용을 따로 두고 동결한 뒤 한 번 쟀습니다. "
     "채점은 사람 손 없이 코드로 하고, 채점 코드를 고치면 저장된 답을 전부 다시 채점해 파일로 남겼습니다. 규칙을 고칠 때마다 개발용 전체로 회귀를 돌리고, 증상만 준 AI · 원본 통째 · 단순 규칙 · 실제 Claude Code 를 기준선으로 뒀습니다. "
     "사람 셋이 시험용 답 30개를 채점해 해로운 첫 조치가 없음을 확인했고, 시험용을 다시 읽은 일과 절차 위반까지 기록으로 공개했습니다.", SEC["a2"])
cells = [("사전 등록(11/12)", "방법 · 채점 · 비교를 먼저 적고 \"반대로 나와도 그대로 보고\""),
         ("개발용 / 시험용 분리", "시험용 66건은 따로 두고 코드로 막음 · 12/4 15시 동결 뒤 한 번 측정"),
         ("코드 채점", "1순위 · 틀린 지목 · 판단 보류 · 인용 증거 — 결함을 고치면 저장된 답 전부를 다시(파일로)"),
         ("회귀", "규칙을 고칠 때마다 개발용 전체 — 12/9 247건에서 바뀐 순위 0"),
         ("기준선", "증상만 AI 0/165 · 원본 통째 36/49 · CPU 1위 규칙 13/55 · 실제 Claude Code 12/36"),
         ("사람 채점", "팀원 셋 × 시험용 답 30개 — 해로운 첫 조치 0 (세 사람의 일치도는 낮아 설명 품질 보증은 아님)"),
         ("약점 공개", "시험용을 다시 읽은 기록 · 11/15 절차 위반 7건(빼도 47/49) · 측정한 판 ≠ 배포한 판"),
         ("실행 출처", "실행마다 커밋 · 엔진 sha256 · 채점 코드 sha256 기록(12/9~)")]
for i, (h, t) in enumerate(cells):
    x = 0.6 + (i % 2) * 6.18
    yy = 1.6 + (i // 2) * 1.25
    box(s, x, yy, 5.95, 1.12, fill=A5 if i in (0, 1) else BG2)
    text(s, x + 0.25, yy + 0.12, 5.5, 0.4, h, size=16, bold=True, color=A1)
    text(s, x + 0.25, yy + 0.52, 5.5, 0.6, t, size=13, color=TX2)
S["trust"] = s

# ============================== 예상과 달랐던 점 ==============================
s, k = new_slide()
page(s, "예상과 달랐던 점 — 무엇을 보고, 어떻게 넘었고, 무엇이 남았나", k,
     "테스트 PC 30일 로그(11월) · 참여자 4명 5일 109건(11/12~16) · 계획 문서 11/10 · 보안 영향 측정 11/11(모듈 설치 전) · 블루스크린 12/9(실험실 가상 PC)",
     "[목표 시간] 90초\n\n예상과 달랐던 점 넷입니다. 첫째, 프로그램끼리의 충돌이 흔할 줄 알았는데 실제 크래시 자체가 드물었고, 재현한 실제 사례는 모두 프로그램 자체의 버그였습니다. 그래서 원인을 아는 사고를 실험실에서 만들어 쟀습니다. "
     "둘째, 보안 프로그램이 주범일 줄 알았는데 영향은 작았고, 오히려 엔진이 죄 없는 안티치트를 지목하고 있어 규칙을 고쳤습니다. 셋째, 규칙만으로는 어려울 줄 알았는데 시험용에서 53/55 가 나왔습니다. "
     "넷째, 블루스크린과 하드웨어 고장은 일부러 일으키기도, 자료를 얻기도 어려웠습니다. 미니덤프에서 원인 드라이버를 읽는 데까지 갔지만 검증한 덤프는 하나입니다.", SEC["surprise"])
rows = [[("프로그램 충돌이\n흔할 것", {"bold": True, "color": TX1}), "실제 크래시가 드물다: 테스트 PC 30일 실제 크래시 12건(모두 수집기가 꺼진 때) · 참여자 5일 109건도 서로 다른 일은 열 가지 남짓 · 재현한 실제 사례 9건 모두 프로그램 자체의 버그",
         ("원인을 아는 사고를 실험실 가상 PC 에서 만들어 잼(개발용 247 · 시험용 66) · 공개 이슈의 실제 버그 7종 재현", {"color": A1}), ("실제 PC 정답률은 없다", {"color": A3})],
        [("보안 프로그램이\n주범일 것", {"bold": True, "color": TX1}), "금융보안 상주물은 PC 전체 약 3.6%(모듈 하나 0.9%) · 은행 페이지를 배경에 둔 영향 Blender 0.0% · 오히려 엔진이 죄 없는 안티치트를 50/56 지목",
         ("\"직접 근거\" 항 — 꺼진 프로그램 자신이 1순위 0 → 56/56", {"color": A1}), ("보안 SW 실측은 계정 제재 위험으로 중단", {"color": A3})],
        [("규칙 진단은\n어려울 것", {"bold": True, "color": TX1}), "11/10 전망: 외부 사례 1순위 17% → 시험용 엔진만 53/55(단순 CPU 규칙 13)",
         ("사고 직전 자원 요약 · 종료 코드 · 대기 사슬 — 틀린 것은 모두 \"후보에 없음\"", {"color": A1}), ("처음 보는 Windows 작업 0/2", {"color": A3})],
        [("블루스크린 · 하드웨어도\n잴 수 있을 것", {"bold": True, "color": TX1}), "일부러 일으켜야 하고 이 PC 기록 0건 · 가상 PC 는 온도 · WHEA 를 못 만듦 · CPU 온도는 Defender 가 센서 드라이버를 막음 · 엔진이 블루스크린을 '전원'으로 오판",
         ("미니덤프에서 원인 드라이버를 읽음(0xD1 · myfault.sys 65%) · 블루스크린 코드 규칙", {"color": A1}), ("검증한 덤프 1개 · 실제 고장 실측 없음", {"color": A3})]]
table(s, 0.6, 1.55, [2.1, 4.75, 3.2, 2.08], rows, header=["예상", "실제 — 데이터", "넘은 방법", "아쉬운 점"], size=12, row_h=1.15, fill_rows={})
S["surprise1"] = s

s, k = new_slide()
page(s, "그 밖에 배운 것 — 문제는 능력보다 기록 · 시점 · 한 줄이었다", k,
     "웹 사례 연구(12/3) · 세 방법 실험 A-5(12/6) · 웹 찾기 W3h(12/9) · 모델 비교 H-1(12/9) — 모두 개발용",
     "[목표 시간] 40초\n\n네 가지를 더 배웠습니다. Windows 는 느려짐과 탭 크래시를 남기지 않아서, 브라우저가 스스로 남기는 보고서 파일로 1초 안팎에 표시하게 했습니다. "
     "Claude Code 도 느린 중에 물으면 맞혔습니다 — 능력이 아니라 시점의 문제였습니다. 웹에서 고친 판을 찾을 때는 사용자의 한 줄이 짧으면 3/14, 자세하면 9/14 였습니다. "
     "모델을 올려도 범인 맞히기는 천장이라, 기본 모델은 가장 싼 Haiku 로 두었습니다.", SEC["surprise"])
cards = [("Windows 는 느려짐 · 탭 크래시를 남기지 않는다", "브라우저 탭이 죽은 16건 중 그 브라우저를 가리키는 이벤트 0", "→ 브라우저의 자체 보고서 파일 · 종료 코드로 0.6~2.8초 뒤 스스로 표시"),
         ("문제는 능력이 아니라 시점", "Claude Code 도 느린 중에 물으면 6/6 · 끝난 뒤에는 0/9", "→ 사고 전부터 메모리에 기록해 두는 블랙박스"),
         ("사용자의 한 줄이 결과를 가른다", "고친 판 찾기: 한 줄 없음 0/21 · 팀원의 짧은 한 줄 3/14 · 자세한 한 줄 9/14", "→ 증상 창에서 기능 · 파일 · 명령을 구체적으로 받기"),
         ("모델을 올려도 천장", "개발용 97건 1순위 Haiku 96 · Sonnet 96 · Opus 97 · Fable 97 · 답 1개 0.002 → 0.166달러", "→ 기본은 Haiku, 엔진이 약할 때만 상위 모델")]
for i, (h, a, b) in enumerate(cards):
    x = 0.6 + (i % 2) * 6.18
    yy = 1.6 + (i // 2) * 2.5
    box(s, x, yy, 5.95, 2.3)
    text(s, x + 0.3, yy + 0.2, 5.4, 0.5, h, size=17, bold=True, color=A1)
    text(s, x + 0.3, yy + 0.8, 5.4, 1.4, [a, [(b, {"bold": True, "color": TX1})]], size=14, color=TX2, space=6)
S["surprise2"] = s

# ============================== 발전 가능성 ==============================
s, k = new_slide()
page(s, "처음에 못 풀던 것도 데이터가 쌓이며 풀렸다 — 그리고 다음", k,
     "날짜 · 전 → 후는 실험 기록 그대로(docs/evaluation-design-v3.md · collector/NOTES.md) · \"시험용\" 표시가 없으면 개발용 고친 폭",
     "[목표 시간] 70초\n\n처음에 풀지 못하던 것들이 데이터가 쌓일 때마다 풀렸습니다. 사고 직전 자원 요약을 읽자 시험용 23 이 45 가 됐고, 종료 코드로 51, 실제 참여자 기록을 보고 꺼진 프로그램 자신을 1순위로 고쳤습니다. "
     "웹 사례에서 Firefox 를 맞히는 몫이 52 에서 82 퍼센트가 됐고, 대기 사슬 칸 하나로 0/30 이 30/30 이 됐습니다. 사람 채점 메모로 되돌리는 법이 49 에서 98 퍼센트가 됐습니다. "
     "다음은 엔진이 직접 '근거 없음'을 내게 해 AI 호출을 줄이고, 약할 때만 상위 모델을 부르고, 사용자의 '해결됨 · 아님'이 5건 쌓이면 실제 해결률로 바꾸는 순환 — 설계는 돼 있고 실제 사용자로 돌리는 것이 남았습니다.",
     SEC["grow"])
items = [("11/14", "사고 직전 자원 요약", "시험용 23 → 45"), ("11/16", "종료 코드로 끝난 프로그램", "45 → 51"), ("11/17", "참여자 기록 → 직접 근거", "0 → 56/56"),
         ("12/3", "웹 사례 → 같은 이름 합계 · 보고서", "Firefox 52% → 82%"), ("12/4", "대기 사슬 칸", "0/30 → 30/30"), ("12/6", "사람 채점 메모 → 지시문 p7", "49% → 98%"),
         ("12/9", "블루스크린 미니덤프", "\"커널 드라이버\" → myfault.sys")]
text(s, 0.6, 1.55, 6.8, 0.4, "데이터가 쌓이며 풀린 것", size=17, bold=True, color=A1)
for i, (d, w, r) in enumerate(items):
    yy = 2.05 + i * 0.64
    box(s, 0.6, yy, 6.8, 0.56, fill=BG2 if i % 2 == 0 else BG1)
    text(s, 0.75, yy, 0.8, 0.56, d, size=13, bold=True, color=TX2, anchor=MSO_ANCHOR.MIDDLE)
    text(s, 1.6, yy, 3.3, 0.56, w, size=13, anchor=MSO_ANCHOR.MIDDLE)
    text(s, 4.9, yy, 2.4, 0.56, r, size=14, bold=True, color=A1, anchor=MSO_ANCHOR.MIDDLE)
box(s, 7.7, 1.55, 5.03, 5.0, fill=A5)
text(s, 7.95, 1.7, 4.6, 0.4, "다음", size=17, bold=True, color=A1)
for i, t in enumerate(["엔진에 \"근거 없음\" 몫 → AI 호출 줄이기", "엔진이 약할 때만 상위 모델(라우팅)", "\"해결됨 / 아님\" 5건 → 실제 해결률(설계됨)",
                       "참여자 기록에 정답 붙이기 → 실제 PC 정답률", "새 종류만으로 된 시험용(10~20건)", "증상 창에서 구체적인 한 줄 받기"]):
    yy = 2.25 + i * 0.7
    arrow(s, 7.95, yy + 0.07, w=0.3, h=0.26, color=A1)
    text(s, 8.4, yy, 4.2, 0.6, t, size=14)
S["grow"] = s

# ============================== 결론 ==============================
s, k = new_slide()
page(s, ["결론: 처음 세운 목표 8개 —", "넷은 넘었고(단서 둘) · 셋은 일부 · 하나는 못 했다"], k,
     "11/2 계획서의 필수 목표 8개(docs/scope-and-progress.md 판정) · 가산 목표: 점검 비용 30% 감소 → 약 77%(팀 시나리오 · 추정 비용) · 24시간 부하 → 7.4시간까지 · SUS 안 함",
     "[목표 시간] 60초\n\n처음 세운 목표로 마무리하겠습니다. 원인을 1순위로 맞히는 것은 목표 85% 를 넘어 시험용 96% 였고, 자동 감지와 상시 부담, 증상만 받은 챗봇보다 높은 정답률은 충족했습니다. "
     "깨끗한 PC 에서의 오탐은 AI 를 포함한 제품으로는 충족했지만 엔진 화면만으로는 못 했습니다. 조치의 안전과 실사례는 일부이고, 사용자 피드백으로 규칙을 고치는 순환은 하지 못했습니다. "
     "정리하면, 기록을 남기면 일반 사용자가 말할 수 없는 원인까지 싸고 안전하게 찾을 수 있다는 것을 실험으로 보였고, 남은 것은 실제 PC 의 정답과 피드백 순환입니다.", SEC["end"])
rows = [["1", "원인 · 층 정확도 85%", "원인 1순위 96%(시험용 53/55 — 엔진만 · 제품 모두) · 층은 따로 재지 않음", ("넘음 · 층 미측정", {"color": A1, "bold": True})],
        ["2", "오탐 10% 이하", "깨끗한 PC 8건: AI 는 모두 \"문제 없음\" · 엔진 화면은 8건 모두 누군가를 지목", ("제품 충족 · 엔진 미충족", {"bold": True})],
        ["3", "자동 감지 95% · 상시 CPU 0.5% 이하", "시험 크래시 9/9 × 두 라운드 · CPU 0.13%", ("충족", {"color": A1, "bold": True})],
        ["4", "보호 목록 위반 0 · 원복 100%", "위반 0 · 원복은 수준 3 에서 실제로(27초), 수준 2 는 단위 시험만", ("일부", {"bold": True})],
        ["5", "범위 밖 조치 0 · 사실 일치 95%", "첫 조치 적절 66/66 · 사람 채점 해로운 첫 조치 0 · 사실 일치는 재지 않음", ("일부", {"bold": True})],
        ["6", "증상만 받은 챗봇보다 정답률 높음", "증상만 0/165 · 같은 49건 원본 통째 36 대 제품 47(p ≈ 0.001)", ("충족", {"color": A1, "bold": True})],
        ["7", "실사례 20건 이상", "참여자 PC 기록 109건(정답 없음)", ("일부", {"bold": True})],
        ["8", "규칙 갱신 순환 1회", "사람이 고치고 회귀로 확인 — 사용자 피드백 순환은 못 함", ("미충족", {"color": A3, "bold": True})]]
table(s, 0.6, 1.62, [0.45, 3.4, 6.0, 2.28], rows, header=["", "목표", "결과", "판정"], size=13, row_h=0.56)
S["kpi"] = s

s, k = new_slide(dark=True)
page(s, ["기록을 남기고, 규칙으로 좁히고,", "AI 로 다시 보고, 사용자가 고른 만큼만 고친다"], None, None,
     "[목표 시간] 20초\n\n사고가 끝난 뒤에는 남아 있는 것만 볼 수 있습니다. 그래서 기록을 남기고, 규칙으로 좁히고, AI 로 다시 보고, 사용자가 고른 만큼만 고칩니다. 감사합니다. "
     "질문을 받겠습니다 — 테스트컴의 추적 화면도 그 자리에서 보여 드릴 수 있습니다.", dark=True)
for i, wd in enumerate(["기록", "규칙", "AI", "동의"]):
    x = 0.6 + i * 3.1
    dot(s, x, 2.85, 0.28, A1)
    text(s, x + 0.45, 2.62, 2.4, 0.75, wd, size=34, bold=True, color=BG1)
band(s, 0.6, 4.4, 12.13, h=0.42, pre_frac=0.86, dark=True)
text(s, 0.6, 6.45, 12.13, 0.4, "PC Crash Analyzer · 중앙대학교 캡스톤 7조 · 질의응답", size=14, color=A2)
S["end"] = s

# ============================== 부록 ==============================
s = prs.slides.add_slide(CONTENT)
page(s, "부록 — 질문이 나오면 넘겨 보인다", None, None, "본편은 여기서 끝난다. 질문이 나오면 해당 부록으로 넘긴다(슬라이드 번호를 치고 Enter).")
text(s, 0.9, 1.9, 11.5, 4.0, ["1  세 방법 실험 — 사고별로 무엇을 보고 뭐라고 답했나", "2  시험용 66건 — 방법별 표", "3  사람 채점과 쓰지 않기로 한 지표",
                              "4  측정한 판과 배포한 판 · 시험용을 다시 읽은 기록"], size=20, space=14)
S["app_div"] = s

s = prs.slides.add_slide(CONTENT)
page(s, "측정한 판과 배포한 판 · 시험용을 다시 읽은 기록", None, "docs/final-ppt-prompt.md 6절 B-7 · B-9 · docs/review-2026-12-09.md",
     "발표 판이 96% 인가라는 질문에: 96% 는 12/4 판으로 잰 값이고, 발표 판은 엔진만 시험용에서 다시 쟀다(53/55 같음). AI 쪽의 변경(지시문 p7 · 원본 골라 읽기)은 개발용으로만 확인했다. "
     "시험용은 사전 등록한 측정을 한 번 했고, 그 뒤 사후 방법과 엔진 판 비교로 더 읽었다 — 그 결과를 보고 고친 것은 P3 도구 r2 하나다.")
text(s, 11.53, 0.2, 1.2, 0.3, "부록 4", size=14, bold=True, color=A1, align=PP_ALIGN.RIGHT)
table(s, 0.6, 1.5, [2.2, 2.9, 3.4, 3.63], [["엔진", "동결판(12/4)", "12/9 판(블루스크린 규칙)", ("시험용 53/55 — 같은 2건을 놓침(12/9)", {"color": A1})],
                                          ["AI 지시문", "p6", "p7(되돌리는 법)", "개발용 61건에서 범인 49/49 유지"],
                                          ["AI 에 주는 것", "A4(요약 + 엔진 진단)", "[AI 설명] 기본 P3 r2 · 스테이션 A4", "P3 r2 는 시험 결과를 본 뒤 고친 도구(사후)"],
                                          ["웹 찾기", "—", "w3-2026-12-09b", "개발용 16/21(상한) · 팀원의 한 줄 3/14"]],
      header=["", "시험용 96% 를 잰 판", "발표 · 테스트컴 판(12.09.6)", "발표 판을 시험용에서 쟀나"], size=12, row_h=0.48)
table(s, 0.6, 4.05, [2.2, 5.0, 4.93], [["11/15 새벽", "절차 위반: 시험용 실행 7개에 엔진이 돎", "결과를 보고 바꾼 것 없음 · 7건을 빼도 47/49"],
                                      ["12/4 15:12~16:09", "사전 등록한 측정(A0 · A3 · A4 × 세 모델, A2)", "각 한 번"],
                                      ["12/4 ~ 12/6", "사후 A2c · P3 r1 · r2, 엔진만 4번, 원본 훑기 1번", "결과를 보고 고친 것은 P3 도구 r2 하나"],
                                      ["12/9", "12/9 엔진 · CPU 1위 규칙 · 재채점(파일로)", "바뀐 답은 P3 r1 의 2개뿐"]],
      header=["언제", "무엇", "본 것 · 바꾼 것"], size=12, row_h=0.48)
S["app_ver"] = s

# ============================== kept slides: edits ==============================
cover, video, three, grid = old[0], old[2], old[5], old[6]
app1, app2, app3, app4, app5, app6 = old[15], old[16], old[17], old[18], old[19], old[20]
cover.notes_slide.notes_text_frame.text = ("[목표 시간] 10초\n\n안녕하세요, 캡스톤 7조입니다. 프로그램이 꺼지거나 느려진 순간을 기록해 원인을 찾고, 사용자가 고른 만큼만 고치는 PC Crash Analyzer 입니다. "
                                           "먼저 1분짜리 소개 영상을 보시겠습니다.\n\n[시연 연결] 발표 전에 테스트컴의 스테이션을 켜 둔다(묶음 2026.12.09.6).")
if "show" in video._element.attrib:
    del video._element.attrib["show"]
set_run(video, "예비 영상 자리", "소개 영상 (약 1분)")
set_run(video, "삽입 → 비디오 → 이 틀(12.0 × 6.75인치)에 맞춘다", "삽입 → 비디오 → 이 틀에 맞춘다 · 재생: 자동 실행")
set_run(video, "게임 엔진에서 그림 파일 하나를 가져오자, 오류 창도 코드도 없이 꺼진다", "PC Crash Analyzer — 기록하고, 규칙으로 좁히고, AI 로 다시 보고, 고른 만큼만 고친다")
video.notes_slide.notes_text_frame.text = ("[목표 시간] 60초 — 소개 영상(완성한 기능 · 프로그램 구성)\n\n영상을 넣는 법: [삽입 → 비디오 → 이 디바이스]로 넣고 점선 틀에 맞춘 뒤 [재생 → 시작: 자동 실행]. "
                                           "영상이 끝나면 다음 장에서 짧게만 설명한다(기능 소개는 영상이 대신한다). 영상 원고: docs/intro-video-prompt.md.")
three_no, grid_no = S["hard"], None
# page numbers of the kept main slides are set after ordering (below)
three.notes_slide.notes_text_frame.text = (
    "[목표 시간] 50초\n\n같은 사고 36건을 가상 PC 에 만들고 세 방법을 걸었습니다. 증상만 들은 AI, 그 PC 에 깔린 실제 Claude Code, 그리고 제품입니다. Claude Code 는 흉내가 아니라 실제로 깔아 조사시켰습니다. "
    "범인을 1순위로 맞힌 것은 36건 중 0, 12, 35 건이고, 기본 모델인 Haiku 로는 36건 모두입니다. 첫째는 틀린 것이 아니라 '알 수 없다'고 답했고, 둘째는 다른 프로그램을 범인으로 지목한 것이 8건입니다. "
    "요금은 둘째가 0.106달러, 제품이 Haiku 로 약 3원입니다. 시간은 비슷합니다 — 제품은 사고 뒤 30초를 마저 기록하느라 기다립니다.\n\n[근거] 6절 A · D, 부록 1.")
grid.notes_slide.notes_text_frame.text = (
    "[목표 시간] 50초\n\n갈리는 곳은 하나, 사고가 끝난 뒤에도 흔적이 남아 있는가입니다. Windows 가 적어 둔 사고는 Claude Code 도 15건 중 12건을 찾습니다 — 먼저 인정합니다. "
    "기록이 없는 사고는 끝나면 PC 에 남는 것이 없어 21건 중 0 이고, 다섯 번은 Defender 를 지목했습니다. 느린 중에 물으면 Claude Code 도 6건을 모두 맞힙니다 — 능력이 아니라 시점입니다. "
    "제품은 끝난 뒤의 기록으로 Sonnet 35/36, Haiku 36/36 입니다.\n\n[근거] A-4 · A-5 · A-7 · A-8(다음 장 · 부록 1). 점 = 답 하나(Sonnet, 세 번씩).")
set_run(app2, "부록 2", "장점 ①")
set_run(app4, "부록 4", "장점 ②")
set_run(app5, "부록 5", "장점 ②")
set_run(app3, "부록 3", "부록 2")
set_run(app6, "부록 6", "부록 3")

# ============================== order ==============================
main = [cover, video, S["problem"], S["structure"], S["ui1"], S["ui2"], S["trace"],
        three, grid, S["hard"], S["raw"], app2,
        S["exp"], S["history"], S["engine"], app4, S["mech"], S["evolve"], S["test"], S["trust"], app5,
        S["surprise1"], S["surprise2"], S["grow"], S["kpi"], S["end"]]
appendix = [S["app_div"], app1, app3, app6, S["app_ver"]]
keep = main + appendix
# number the kept main slides (three-way table, dot grid) by their place
for sl in (three, grid):
    num = str(main.index(sl) + 1)
    for sh in sl.shapes:
        if sh.name == "장 번호" and sh.has_text_frame and sh.text_frame.paragraphs[0].runs:
            sh.text_frame.paragraphs[0].runs[0].text = num
# renumber the generated slides by their place too (they were numbered in creation order)
for sl in main:
    for sh in sl.shapes:
        if sh.name == "장 번호" and sh.has_text_frame and sh.text_frame.paragraphs[0].runs and sl not in (three, grid):
            sh.text_frame.paragraphs[0].runs[0].text = str(main.index(sl) + 1)
lst = prs.slides._sldIdLst
ids = list(lst)
by = {id(sl): sid for sl, sid in zip(list(prs.slides), ids)}
keep_ids = [by[id(sl)] for sl in keep]
for sid in ids:
    if sid not in keep_ids:
        prs.part.drop_rel(sid.rId)
    lst.remove(sid)
for sid in keep_ids:
    lst.append(sid)
prs.save(OUT)
print("slides:", len(keep_ids), "main:", len(main))
