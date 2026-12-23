"""Build the 12/11 final deck from docs/final-ppt-prompt.md (12/9 form: no live demo, test PCs, chapters 3-8 and 11 are the core).
Base: the 12/6 deck with its numbers updated (theme, layouts, cover, the three-way dot grid, appendix 1-6 are kept).
    uv run --with python-pptx python build_deck.py <base.pptx> <out.pptx> <w3h-json>"""
import json
import sys

from pptx import Presentation
from pptx.chart.data import CategoryChartData
from pptx.dml.color import RGBColor
from pptx.enum.chart import XL_CHART_TYPE, XL_LABEL_POSITION, XL_MARKER_STYLE
from pptx.enum.dml import MSO_LINE, MSO_THEME_COLOR as T
from pptx.enum.shapes import MSO_SHAPE
from pptx.enum.text import MSO_ANCHOR, PP_ALIGN
from pptx.util import Inches, Pt

BASE, OUT = sys.argv[1], sys.argv[2]
W3H = json.loads(sys.argv[3]) if len(sys.argv) > 3 else {}
TX1, TX2, BG1, BG2 = T.TEXT_1, T.TEXT_2, T.BACKGROUND_1, T.BACKGROUND_2
A1, A2, A3, A5 = T.ACCENT_1, T.ACCENT_2, T.ACCENT_3, T.ACCENT_5
GRID = RGBColor(0xD3, 0xDC, 0xD7)

prs = Presentation(BASE)
layouts = {l.name: l for l in prs.slide_layouts}
CONTENT, DARK = layouts["CONTENT"], layouts["DARK"]


def I(v):
    return Inches(v)


def text(slide, x, y, w, h, lines, size=16, bold=False, color=TX1, align=PP_ALIGN.LEFT, anchor=MSO_ANCHOR.TOP, name=None, space=0):
    """lines: str | list of (str | list of (text, opts))"""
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


def box(slide, x, y, w, h, fill=BG2, shape=MSO_SHAPE.ROUNDED_RECTANGLE, line=None, radius=0.06, dash=False, name=None):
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
    if name:
        s.name = name
    return s


def page(slide, title, number, footer, notes, dark=False):
    text(slide, 0.6, 0.42, 12.13, 1.05, title, size=30, bold=True, color=BG1 if dark else TX1, anchor=MSO_ANCHOR.TOP, name="제목")
    if footer:
        text(slide, 0.6, 6.9, 11.35, 0.36, footer, size=12, color=TX2, name="출처 줄")
    if number:
        text(slide, 12.13, 6.9, 0.6, 0.36, str(number), size=12, color=A2, align=PP_ALIGN.RIGHT, name="장 번호")
    slide.notes_slide.notes_text_frame.text = notes


def arrow(slide, x, y, w=0.42, h=0.34, color=A2):
    s = slide.shapes.add_shape(MSO_SHAPE.RIGHT_ARROW, I(x), I(y), I(w), I(h))
    s.fill.solid()
    s.fill.fore_color.theme_color = color
    s.line.fill.background()
    s.shadow.inherit = False
    return s


def band(slide, x, y, w, h=0.42, pre_frac=0.82, labels=True, dark=False):
    """the time band: 5 minutes before (light to dark green blocks), the incident (dot), 30 s after"""
    pre_w = w * pre_frac
    n = 10
    tints = [0.86, 0.80, 0.74, 0.66, 0.58, 0.50, 0.40, 0.30, 0.18, 0.0]
    hue = A1
    if dark:   # like the cover: dark teal to bright mint on the navy background
        tints, hue = [-0.62, -0.56, -0.50, -0.44, -0.37, -0.30, -0.22, -0.14, -0.07, 0.0], T.ACCENT_4
    bw = pre_w / n
    for i in range(n):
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
    d = 0.26
    dot = slide.shapes.add_shape(MSO_SHAPE.OVAL, I(x + pre_w + 0.06 - d / 2), I(y + h / 2 - d / 2), I(d), I(d))
    dot.fill.solid()
    dot.fill.fore_color.theme_color = BG1 if dark else TX1
    dot.line.fill.background()
    dot.shadow.inherit = False
    if labels:
        c = BG1 if dark else TX1
        text(slide, x, y + h + 0.12, 2.0, 0.4, "5분 전", size=16, color=c)
        text(slide, x + pre_w - 0.94, y - 0.52, 2.0, 0.4, "사고", size=16, bold=True, color=c, align=PP_ALIGN.CENTER)
        text(slide, x + w - 2.0, y + h + 0.12, 2.0, 0.4, "30초 뒤", size=16, color=c, align=PP_ALIGN.RIGHT)


new = {}

# ---------------- 2. 문제
s = prs.slides.add_slide(CONTENT)
page(s, "사고가 끝나면 PC 에 남는 것이 없다 — 그래서 앞 5분을 남긴다", 2,
     "증상만 들은 AI: 가장 강한 모델(Opus · Fable)도 32건 중 0 · 쓰던 프로그램 이름까지 주면 21건 중 11 · 12 (G-12 · 개발용 · 실험실 가상 PC)",
     "[목표 시간] 40초 (0:15~0:55)\n\n"
     "교수님께서 물으신 'AI 에게 물으면 되지 않나'의 답이 이 발표의 뼈대입니다. 증상만 들은 AI 는 가장 강한 모델도 원인을 말하지 못했습니다. "
     "쓰던 프로그램 이름 하나를 더 주면 강한 모델은 절반쯤 맞혔습니다 — 나머지 절반, 특히 이름을 댈 수 없는 느려짐을 찾으려면 기록이 있어야 합니다. "
     "그래서 사고 앞뒤의 기록을 남기고, 그 기록으로 판단하는 알고리즘을 만들었습니다. 저 컴퓨터들이 실제 프로그램으로 그 과정을 발표 내내 되풀이하고 있습니다 — 끝나고 보여 드리겠습니다.\n\n"
     "[근거] G-12(12/9, 개발용 · 사후): 증상만 Opus 0/32 · Fable 0/32 → 제품 Opus 31/31 · Fable 31/31. 증상 + 쓰던 프로그램 이름(A0t, 21건): Opus 11/21(틀린 지목 5) · Fable 12/21.\n"
     "[시연 연결] 손으로 테스트컴을 가리킨다. 화면은 바꾸지 않는다.")
callout = s.shapes.add_shape(MSO_SHAPE.ROUNDED_RECTANGULAR_CALLOUT, I(0.9), I(2.2), I(4.4), I(1.25))
callout.fill.solid()
callout.fill.fore_color.theme_color = BG1
callout.line.color.theme_color = TX1
callout.line.width = Pt(2)
callout.shadow.inherit = False
tf = callout.text_frame
tf.text = "갑자기 꺼졌어요"
tf.paragraphs[0].alignment = PP_ALIGN.CENTER
r = tf.paragraphs[0].runs[0]
r.font.size = Pt(30)
r.font.color.theme_color = TX1
text(s, 2.4, 3.85, 1.4, 1.8, "?", size=110, bold=True, color=A2, align=PP_ALIGN.CENTER)
band(s, 6.3, 3.3, 6.4, h=0.5)
text(s, 6.3, 4.45, 6.4, 0.5, "늘 메모리에만 기록하다가, 사고 때 이 구간만 남긴다", size=18, color=TX2, align=PP_ALIGN.CENTER)
box(s, 0.6, 5.75, 12.13, 0.7, fill=A5)
text(s, 0.85, 5.75, 11.6, 0.7, "지금 이 방의 테스트컴들(Godot · Blender · Chrome …)에서 사고가 되풀이되고 있습니다", size=18, bold=True, color=A1, anchor=MSO_ANCHOR.MIDDLE)
new[2] = s

# ---------------- 3. 구조
s = prs.slides.add_slide(CONTENT)
page(s, ["진단은 네 부분이다 —", "기록하고, 규칙으로 좁히고, AI 가 다시 보고, 고른 만큼만 고친다"], 3,
     "엔진 계산 0.012초(사고 뒤 30초를 마저 기록한 다음) · 시험용 깨끗한 PC 8건: 엔진은 모두 누군가를 1순위로, AI 는 모두 \"문제 없음\"(B-4)",
     "[목표 시간] 50초 (0:55~1:45)\n\n"
     "진단은 네 부분입니다. 수집기가 사고 앞 5분과 뒤 30초를 남기고, 규칙 엔진이 인터넷 없이 요금 0 으로 범인 후보와 점검 순서를 내고, AI 가 엔진이 정리한 것을 다시 보고, 실행기가 사용자가 고른 수준까지만 고칩니다.\n"
     "왜 엔진과 AI 를 나눴는지 셋입니다. 첫째, 엔진은 싸고 빠르고 같은 입력에 같은 답을 냅니다. 둘째, 엔진은 문제가 없어도 누군가를 1순위로 냅니다 — 시험용 깨끗한 PC 8건 모두 그랬고, AI 단계가 8건 모두 '문제 없음'으로 걸렀습니다. "
     "셋째, 원본을 AI 에 통째로 주면 비싸고 덜 맞습니다(7장). 그래서 엔진이 정리한 것을 AI 에 주는 구조가 됐습니다.\n\n"
     "[근거] B-4, D-2(엔진 계산 0.012초 · 표시 뒤 30초에 진단 화면), B-3.\n[시연 연결] 없음.")
heads = [("수집기", "앞 5분 · 뒤 30초"), ("규칙 엔진", "요금 0 · 0.012초"), ("AI", "요약 + 엔진 판단"), ("실행기", "고른 수준까지")]
bw, gap, y0 = 2.55, 0.643, 2.55
for i, (h, sub) in enumerate(heads):
    x = 0.6 + i * (bw + gap)
    box(s, x, y0, bw, 2.0, fill=A5 if i == 2 else BG2)
    text(s, x + 0.25, y0 + 0.35, bw - 0.5, 0.6, h, size=26, bold=True, color=A1 if i == 2 else TX1)
    text(s, x + 0.25, y0 + 1.1, bw - 0.5, 0.7, sub, size=17, color=TX2)
    if i < 3:
        arrow(s, x + bw + (gap - 0.42) / 2, y0 + 0.83, color=A1 if i == 1 else A2)
text(s, 0.6 + 2 * bw + gap - 0.9, y0 - 0.62, 2.6, 0.45, "AI 에 주는 것을 설계", size=16, bold=True, color=A1, align=PP_ALIGN.CENTER)
text(s, 0.6, 5.05, 12.13, 1.0, [[("엔진: ", {"bold": True}), ("문제 없는 PC 에서도 누군가를 1순위로", {})],
                                [("AI: ", {"bold": True, "color": A1}), ("그 8건을 모두 \"문제 없음\"으로 거름", {"color": A1})]], size=18, color=TX2, space=4)
new[3] = s

# ---------------- 4. 엔진의 계산
s = prs.slides.add_slide(CONTENT)
page(s, ["엔진은 세 번 계산한다 —", "어느 층인가 · 누가 범인인가 · 무엇부터 확인하나"], 4,
     "규칙의 숫자는 대부분 규칙 파일에(점검 29 · 조치 39 · 해결책 37 — 자원 기준값 일부는 코드에) · 숫자마다 근거 문서 · 점검 비용과 120분은 팀 추정치",
     "[목표 시간] 60초 (1:45~2:45)\n\n"
     "엔진은 세 번 계산합니다. 첫째, 층 판정입니다 — 신호마다 가중치를 더해 정규화합니다. 증상이 프로그램 하나면 소프트웨어, 하드웨어 오류 기록이면 하드웨어 쪽으로 기웁니다. "
     "둘째, 후보와 점수입니다. 후보는 로드된 모듈 · 드라이버 · 백신 · 변경 이력 · 오류 모듈 · 자원 사용 · 대기 사슬에서 만들고, 점수는 사전 비중 · 시간 상관 · 공존 · 사례 · 직접 근거의 합에 층과 국소성을 곱합니다. "
     "그 점수를 후보끼리의 몫으로 바꿉니다 — 확률이 아니라 몫입니다. '직접 근거'는 11월 실제 참여자 기록에서 꺼진 프로그램이 아니라 상주 안티치트가 1순위로 나오던 것을 보고 넣은 항입니다. "
     "셋째, 점검 순서입니다. 점검마다 '해 봤다면'의 기대 비용 — 점검 비용 더하기 못 찾을 확률 곱하기 120분 — 을 계산해 가장 싼 길을 고르고, 결과가 오면 베이즈로 확률을 고칩니다. "
     "점검 비용과 120분은 팀의 추정치입니다.\n\n[근거] 부록 4(점수식과 기준값의 출처), C-1.\n[시연 연결] 없음.")
pw, pg = 3.85, 0.29
titles = ["① 어느 층인가", "② 누가 범인인가", "③ 무엇부터 확인하나"]
for i in range(3):
    x = 0.6 + i * (pw + pg)
    box(s, x, 1.75, pw, 4.55)
    text(s, x + 0.3, 1.95, pw - 0.6, 0.5, titles[i], size=22, bold=True)
x = 0.6
for j, (lab, frac, c) in enumerate([("소프트웨어", 0.85, A1), ("드라이버", 0.35, A2), ("하드웨어", 0.18, A2)]):
    yy = 2.85 + j * 0.85
    text(s, x + 0.3, yy, 1.4, 0.45, lab, size=15, color=TX2, anchor=MSO_ANCHOR.MIDDLE)
    b = box(s, x + 1.7, yy + 0.05, 1.85 * frac, 0.36, fill=c, shape=MSO_SHAPE.RECTANGLE)
text(s, x + 0.3, 5.45, pw - 0.6, 0.6, "신호마다 가중치 → 정규화", size=15, color=TX2)
x = 0.6 + pw + pg
text(s, x + 0.3, 2.75, pw - 0.6, 1.6, ["점수 =", "(사전 + 시간 상관 + 공존", "+ 사례 + 직접 근거)", "× 층 × 국소성"], size=16, color=TX1, space=2)
text(s, x + 0.3, 4.6, pw - 0.6, 0.6, "몫 = 점수 ÷ 합", size=24, bold=True, color=A1)
text(s, x + 0.3, 5.45, pw - 0.6, 0.6, "후보끼리 나눈 몫 — 확률 아님", size=15, color=TX2)
x = 0.6 + 2 * (pw + pg)
text(s, x + 0.3, 2.75, pw - 0.6, 1.4, ["기대 비용 =", "점검 비용", "+ 못 찾을 확률 × 120분"], size=16, color=TX1, space=2)
text(s, x + 0.3, 4.6, pw - 0.6, 0.6, "가장 작은 것부터", size=24, bold=True, color=A1)
text(s, x + 0.3, 5.45, pw - 0.6, 0.6, "결과가 오면 베이즈로 갱신", size=15, color=TX2)
new[4] = s

# ---------------- 5. 실험의 규모와 축
s = prs.slides.add_slide(CONTENT)
page(s, "실험: 6,946번 호출 · 5,437개 답 — 무엇을 바꿔 가며 쟀나", 5,
     "같은 사례 · 같은 채점 코드(1순위 · 틀린 지목 · 판단 보류 · 인용한 증거) · 시험용을 다시 읽은 기록은 부록 3",
     "[목표 시간] 55초 (2:45~3:40)\n\n"
     "11월 12일부터 12월 9일까지 유료 API 를 6,946번 불렀고, 실행 309개에서 5,437개의 답을 채점했습니다. 장부로 202달러입니다. "
     "같은 사례에 같은 채점 코드로, 무엇을 바꿨는지 기록하며 쟀습니다 — 대부분 한 번에 하나씩이고, 둘이 함께 바뀐 곳은 다음 장 표에 그렇게 적었습니다. "
     "채점은 사람이 아니라 코드입니다. 고치면서 본 개발용과, 동결한 뒤 미리 정한 방법으로 한 번 잰 시험용을 나눴습니다 — 발표에서 성능이라고 부르는 숫자는 시험용뿐입니다. "
     "그 뒤 시험용을 다시 읽은 일(사후 방법 · 엔진 판 비교)도 따로 적어 두었습니다.\n\n"
     "[근거] F-1 · F-2 · F-3, B-9. 12/9 오후 유료 2.41달러(범인 없는 21건 · A0t)는 03시 장부 숫자 뒤의 것이다.\n[시연 연결] 없음.")
for i, (num, lab) in enumerate([("6,946", "유료 호출"), ("309", "실행"), ("5,437", "채점한 답")]):
    x = 0.6 + i * 3.1
    text(s, x, 1.45, 3.0, 0.95, num, size=54, bold=True, color=A1)
    text(s, x, 2.35, 3.0, 0.4, lab, size=16, color=TX2)
text(s, 9.9, 1.75, 2.83, 0.9, ["11/12 ~ 12/9", "장부 202.14달러"], size=15, color=TX2, align=PP_ALIGN.RIGHT)
rows = [("AI 에 주는 것", "증상만 → 원본 통째 → 요약 → 요약 + 엔진 진단(제품) → + 원본 골라 읽기"),
        ("모델", "Haiku 5.5 · Sonnet 5.5 · Opus 5.5 · Fable 5.2"),
        ("지시문", "p1 → p7"),
        ("요약의 판", "b1 → b4 (대기 사슬 · 보고서 유형 칸)"),
        ("엔진의 판", "10/29 → 11/14 → 11/16 → 12/4 동결 → 12/6 → 12/9"),
        ("웹 찾기", "기억만 → 검색 → + 판 · 사용자 한 줄 → + 페이지 읽기")]
gt = s.shapes.add_table(len(rows), 2, I(0.6), I(2.95), I(12.13), I(2.4))
tbl = gt.table
tbl.columns[0].width = I(2.4)
tbl.columns[1].width = I(9.73)
tbl.first_row = False
tbl.horz_banding = False
for ri, (a, b) in enumerate(rows):
    tbl.rows[ri].height = I(0.4)
    for ci, val in enumerate((a, b)):
        c = tbl.cell(ri, ci)
        c.fill.solid()
        c.fill.fore_color.theme_color = BG2 if ri % 2 == 0 else BG1
        c.margin_left = I(0.12)
        c.margin_top = c.margin_bottom = I(0.04)
        c.vertical_anchor = MSO_ANCHOR.MIDDLE
        c.text_frame.text = val
        rr = c.text_frame.paragraphs[0].runs[0]
        rr.font.size = Pt(14)
        rr.font.bold = ci == 0
        rr.font.color.theme_color = TX1 if ci == 0 else TX2
for i, (h, sub, fill, fc) in enumerate([("개발용", "고치며 본다", BG2, TX1), ("시험용 66건", "사전 등록 한 번", A1, BG1), ("사후", "성능이라 부르지 않음", BG2, TX1)]):
    x = 0.6 + i * 4.11
    box(s, x, 5.6, 3.91, 1.0, fill=fill)
    text(s, x + 0.25, 5.6, 3.5, 1.0, [[(h + "  ", {"bold": True, "size": 18}), (sub, {"size": 16})]], color=fc, anchor=MSO_ANCHOR.MIDDLE)
new[5] = s

# ---------------- 6. 장치
s = prs.slides.add_slide(CONTENT)
w3h_line = W3H.get("slide6", "")
page(s, ["AI 가 틀리던 곳을 하나씩 고쳤다 —", "모델이 아니라 입력을 고쳐서(개발용)"], 6,
     "시험용에서 확인한 것은 G-2 하나 — 나머지는 개발용에서 고친 폭이고 성능이 아니다 · 시험용 결과는 다음 장" + (" · " + w3h_line if w3h_line else ""),
     "[목표 시간] 75초 (3:40~4:55)\n\n"
     "줄마다 무엇이 틀렸고, 왜 틀렸고, 무엇을 넣어 고쳤는지입니다. 첫 줄, 증상만 들은 AI 는 원인을 말하지 못했습니다 — 수집기의 요약과 엔진의 진단을 주자 맞혔습니다. 다만 시범의 문제 사례 4건입니다. "
     "둘째 줄은 동결한 시험용에서 미리 정한 비교입니다 — 원본을 통째로 주면 같은 49건에서 36, 정리한 기록을 주면 47, 요금은 약 1/90. "
     "셋째 줄, 다른 프로그램을 기다리다 멈춘 사고에서 세 모델이 모두 멈춘 쪽, 피해자를 지목했습니다. 기록에 '누구를 기다리는가'가 없었습니다. 수집기가 그 대기 사슬을 읽게 하고 요약에 칸을 더하자 30번 모두 맞혔습니다. "
     "모델을 바꾼 것이 아닙니다. 단 이 사례들은 그 칸을 재려고 만든 개발용이라 '고친 폭'이라고 부릅니다. "
     "넷째 줄, 설정을 바꾸는 조치에 되돌리는 법이 없던 것을 지시문으로 고쳤습니다. 다섯째 줄, '업데이트하라'만 하고 어느 판인지 몰랐습니다 — 꺼진 프로그램의 판과 사용자의 한 줄을 넣자 21번 중 12번 고친 판을 찾았습니다. "
     "그 한 줄은 정답을 아는 사람이 쓴 것이라 상한입니다." + (" " + W3H.get("notes", "") if W3H.get("notes") else "") + "\n"
     "덧붙임: 모델을 올려 봤습니다 — 개발용 97건에서 네 모델 모두 96~97 이라 범인 맞히기로는 차이를 볼 수 없었습니다.\n\n"
     "[근거] G-1 · G-2 · G-4(+G-5) · G-8 · G-10, H-1.\n[시연 연결] 없음.")
cols = [("", 0.75), ("계기 — 틀린 것", 3.45), ("바꾼 것", 2.6), ("전 → 후", 2.45), ("사례", 2.88)]
data = [("G-1", "증상만으로는 원인을 못 말함", "요약 + 엔진 진단", "0/4 → 11/12", "시범 4건 × 3회"),
        ("G-2", "원본 통째는 비싸고 덜 맞음", "요약(압축)", "36 → 47", "시험용 49건 · 사전 등록 · 1/90"),
        ("G-4", "기다리다 멈춤에서 피해자 지목", "대기 사슬 칸(b4)", "0/30 → 30/30", "개발용 5건 × 세 모델"),
        ("G-8", "조치에 되돌리는 법이 없음", "지시문 p7", "49% → 98%", "개발용 61건 · 범인 49/49 그대로"),
        ("G-10", "어느 판에서 고쳐졌는지 모름", "판 + 사용자 한 줄", "0/21 → 12/21", "개발용 7종 × 3 · 한 줄은 상한")]
gt = s.shapes.add_table(len(data) + 1, len(cols), I(0.6), I(1.75), I(12.13), I(4.7))
tbl = gt.table
for ci, (h, w) in enumerate(cols):
    tbl.columns[ci].width = I(w)
for ri in range(len(data) + 1):
    tbl.rows[ri].height = I(0.55 if ri == 0 else 0.83)
    for ci in range(len(cols)):
        c = tbl.cell(ri, ci)
        c.margin_left = I(0.12)
        c.vertical_anchor = MSO_ANCHOR.MIDDLE
        c.fill.solid()
        if ri == 0:
            c.fill.fore_color.theme_color = TX1
            val, sz, bd, col = cols[ci][0], 14, True, BG1
        else:
            c.fill.fore_color.theme_color = A5 if ri == 2 else (BG2 if ri % 2 == 1 else BG1)
            val = data[ri - 1][ci]
            sz, bd, col = (24, True, A1) if ci == 3 else (15, ci == 0, TX1 if ci in (0, 1) else TX2)
            if ci == 4:
                sz = 13
        c.text_frame.text = val
        if c.text_frame.paragraphs[0].runs:
            rr = c.text_frame.paragraphs[0].runs[0]
            rr.font.size = Pt(sz)
            rr.font.bold = bd
            rr.font.color.theme_color = col
new[6] = s

# ---------------- 7. 시험용 결과
s = prs.slides.add_slide(CONTENT)
page(s, ["같은 시험용 사고에 원본 통째 36 → 정리한 기록 47,", "요금은 1/90"], 7,
     "시험용(12/4 동결 · 사전 등록) · 53/55 의 95% 신뢰구간 88~99% · 틀린 지목 9/198(Haiku) · 증상만 준 AI 0(385번) · 실험실 가상 머신",
     "[목표 시간] 50초 (4:55~5:45)\n\n"
     "규칙과 지시문을 동결한 뒤 미리 정한 방법으로 한 번 쟀습니다. 미리 정한 비교는 원본 통째 대 정리한 기록입니다 — 같은 49건에서 47 대 36, 원본 쪽만 맞힌 사례는 하나도 없고 요금은 약 1/90 입니다. "
     "범인 맞히기는 엔진만으로도 55건 중 53 이고, 엔진의 진단 없이 요약만 준 AI 도 53 입니다 — 이 숫자를 만든 것은 엔진과 요약입니다. "
     "AI 가 더한 것은 깨끗한 PC 8건을 모두 '문제 없음'으로 거른 것과 설명입니다. 세 모델이 같은 96% 인 것은 같은 2건, Windows 검색 색인을 놓쳐서입니다. "
     "틀린 곳은 모두 시험용을 만들 때 개발에 없던 종류, Windows 자체 작업에 있었습니다. 그래서 처음 보는 종류의 사고에서는 아직 근거가 적다고 먼저 말씀드립니다. "
     "제품의 기본 모델은 Haiku 이고 답 하나가 약 3원입니다.\n\n"
     "[근거] B-1 · B-2 · B-3 · B-8. 단서: 3회 반복은 55건 모두 같은 답 — 표본은 55건. 요약만(A3) Haiku 53 · Sonnet 52 · Opus 53. 발표 판(12/9 엔진)도 시험용 53/55(B-7). 시험용을 다시 읽은 기록 B-9.\n[시연 연결] 없음.")
cw = 3.9
stats = [([("47", {"color": A1}), (" : ", {"color": TX2, "size": 48}), ("36", {"color": A2})], "같은 49건 — 제품 : 원본 통째", "원본만 맞힌 사례 0 · p ≈ 0.001"),
         ([("1/90", {"color": A1})], "답 하나의 요금", "0.184 → 0.002달러(Haiku)"),
         ([("53", {"color": TX1}), ("/55", {"color": TX2, "size": 44})], "범인 있는 55건 중", "엔진만 · 요약만 · 제품 — 세 모델")]
for i, (big, lab, sub) in enumerate(stats):
    x = 0.6 + i * (cw + 0.215)
    text(s, x, 1.65, cw, 1.4, [big], size=84, bold=True)
    text(s, x, 3.1, cw, 0.45, lab, size=18, bold=True, color=TX1)
    text(s, x, 3.6, cw, 0.45, sub, size=15, color=TX2)
box(s, 0.6, 4.65, 12.13, 1.6)
text(s, 0.9, 4.8, 6.0, 0.4, "시험용을 만든 계획별 — 미리 적어 둔 나눔", size=15, bold=True, color=TX2)
seg = [("주입한 고장", "42/42", A1), ("실제 프로그램 버그", "11/11", A1), ("Windows 자체 작업", "0/2", A3)]
for i, (lab, val, col) in enumerate(seg):
    x = 0.9 + i * 3.95
    text(s, x, 5.3, 3.8, 0.8, [[(val + "  ", {"bold": True, "size": 30, "color": col}), (lab, {"size": 17, "color": TX1})]], anchor=MSO_ANCHOR.MIDDLE)
new[7] = s

# ---------------- 8. 엔진의 발전
s = prs.slides.add_slide(CONTENT)
page(s, "엔진은 틀릴 때마다 고쳤고, 잃은 사례는 없다", 8,
     "왼쪽 = 시험용 55건(앞의 판들은 시험용 결과를 보지 않고 만듦) · 오른쪽 = 개발용(11/17 은 실제 참여자 PC — 정답 없음)",
     "[목표 시간] 45초 (5:45~6:30)\n\n"
     "엔진의 옛 판들을 같은 시험용 55건에 다시 돌렸습니다. 범인을 1순위로 낸 수가 23, 45, 51, 53 으로 올랐고, 판이 바뀌며 잃은 사례는 없습니다. "
     "앞의 판들은 이 시험용 결과를 보지 않고 만들었습니다. 가장 큰 계단, 23 에서 45 는 느려짐을 읽는 규칙입니다 — 사고 직전 구간의 CPU · 메모리 · 디스크 요약입니다. "
     "'CPU 를 가장 많이 쓴 프로그램'이라는 단순 규칙은 같은 55건에서 13 입니다. 발표에 쓰는 12월 9일 판도 53 입니다. "
     "오른쪽은 틀린 것을 찾아 고친 기록입니다. 고칠 때마다 개발용 전체로 회귀를 돌리고, 12월 9일에는 247건에서 바뀐 순위가 0 이었습니다. "
     "약한 곳도 말씀드립니다: 동결 뒤에 넣은 디스크 규칙은 시험용에서 한 번도 켜지지 않았고, 그 기준값은 사례 하나에서 나온 잠정값입니다.\n\n"
     "[근거] B-6 · B-10 · C-1 · C-2 · C-3 · C-4.\n[시연 연결] 없음.")
cd = CategoryChartData()
cd.categories = ["10/29", "11/14", "11/16", "12/4"]
cd.add_series("범인을 1순위로", (23, 45, 51, 53))
gf = s.shapes.add_chart(XL_CHART_TYPE.LINE_MARKERS, I(0.6), I(1.95), I(6.2), I(3.55), cd)
ch = gf.chart
ch.has_legend = False
ch.has_title = False
ch.font.size = Pt(14)
plot = ch.plots[0]
plot.has_data_labels = True
dl = plot.data_labels
dl.position = XL_LABEL_POSITION.ABOVE
dl.font.size = Pt(22)
dl.font.bold = True
dl.font.color.theme_color = TX1
dl.number_format = "0"
dl.number_format_is_linked = False
ser = plot.series[0]
ser.smooth = False
ser.format.line.color.theme_color = A1
ser.format.line.width = Pt(3.5)
ser.marker.style = XL_MARKER_STYLE.CIRCLE
ser.marker.size = 11
ser.marker.format.fill.solid()
ser.marker.format.fill.fore_color.theme_color = A1
ser.marker.format.line.color.theme_color = A1
va = ch.value_axis
va.minimum_scale = 0
va.maximum_scale = 65
va.major_unit = 20
va.has_major_gridlines = True
va.major_gridlines.format.line.color.rgb = GRID
va.tick_labels.font.size = Pt(12)
va.tick_labels.font.color.theme_color = A2
va.format.line.fill.background()
ca = ch.category_axis
ca.tick_labels.font.size = Pt(15)
ca.tick_labels.font.color.theme_color = TX2
ca.format.line.color.rgb = GRID
text(s, 0.6, 1.55, 6.2, 0.4, "엔진만 · 시험용 55건 중 범인을 1순위로", size=15, bold=True, color=TX2)
text(s, 0.6, 5.55, 6.2, 1.1, ["+22 사고 직전 자원 요약 · +6 기록 없이 꺼진 프로그램", "+2 이른 표시 · 늦은 멈춤",
                             [("12/9 발표 판도 53 · ", {"color": A1, "bold": True}), ("CPU 1위 규칙은 13", {"color": TX2, "bold": True})]], size=13, color=TX2, space=3)
tl_x = 7.35
line = s.shapes.add_shape(MSO_SHAPE.RECTANGLE, I(tl_x + 0.11), I(1.85), I(0.04), I(3.75))
line.fill.solid()
line.fill.fore_color.theme_color = A2
line.line.fill.background()
line.shadow.inherit = False
events = [("11/17 · 참여자 기록", "안티치트 1순위 50/56 → 꺼진 프로그램 56/56"),
          ("12/3 · 탭 24개", "Defender 1순위 → Chrome 61%"),
          ("12/6 · 빠른 디스크", "Defender 46% → 그 프로그램 37%")]
for i, (h, d) in enumerate(events):
    yy = 1.8 + i * 1.25
    dot = s.shapes.add_shape(MSO_SHAPE.OVAL, I(tl_x), I(yy + 0.08), I(0.26), I(0.26))
    dot.fill.solid()
    dot.fill.fore_color.theme_color = A1
    dot.line.fill.background()
    dot.shadow.inherit = False
    text(s, tl_x + 0.5, yy, 4.9, 0.4, h, size=17, bold=True)
    text(s, tl_x + 0.5, yy + 0.45, 4.9, 0.5, d, size=15, color=TX2)
box(s, tl_x, 5.6, 5.38, 0.85, fill=A5)
text(s, tl_x + 0.25, 5.6, 5.0, 0.85, "고칠 때마다 개발용 247건 회귀 — 바뀐 순위 0", size=16, bold=True, color=A1, anchor=MSO_ANCHOR.MIDDLE)
new[8] = s

# ---------------- 10. 조치
s = prs.slides.add_slide(CONTENT)
page(s, "고치는 것은 사용자가 고른 만큼만 — 테스트컴이 지금 하는 일", 10,
     "원복 지점 먼저 · 나빠지면 스스로 되돌림(실험실 27초) · 백신 예외는 동의 뒤에만 · 수준 2 · 3 은 실제 장치로 안 해 봄",
     "[목표 시간] 40초 (7:20~8:00)\n\n"
     "고르지 않은 조치는 하지 않습니다. 수준은 다섯이고 사용자가 시작할 때 고른 수준까지만 실행합니다. 실행 전에 되돌릴 지점을 남기고, 나빠지면 스스로 되돌립니다 — 실험실에서 27초였습니다. "
     "테스트컴의 Godot 은 바퀴마다 꺼지고, 수집기가 Windows 의 오류 기록을 받아 스스로 감지하고, 엔진이 1순위와 근거를 내고, AI 가 같은 기록을 다시 보고, 웹에서 그 버그의 이슈 페이지를 직접 읽어 '어느 판에서 고쳐졌는가'를 찾습니다. "
     "그다음 시연 묶음에 미리 받아 둔 고친 판으로 올려 다시 해 보고 되돌립니다 — 업데이트는 시연용 표시만 바꾸고, 화면에 그렇게 적혀 있습니다. "
     "Chrome 은 수준 1 로 그 브라우저만 끝내고 PC 부하로 확인합니다 — 증상이 사라진 것이지 브라우저를 고친 것은 아닙니다.\n\n"
     "[근거] C-7, E-8, 부록 5.\n[시연 연결] 테스트컴을 가리킨다. " +
     ("오른쪽 그림은 12/9 발표자 PC 에서 같은 묶음(2026.12.09.6)으로 돈 Godot 한 바퀴의 추적 화면이다(꺼짐 → 감지 → 진단 → AI · 웹 → 업데이트 → 확인, 2분 15초, AI 0.098달러). "
      "③+ 칸: 웹에서 이슈 페이지 2쪽을 읽고 고친 판 4.5-dev4 — 시연 묶음의 4.5 와 다르다고 적는다. ④ 칸: 원복 지점 먼저, 업데이트는 시연용 표시. 테스트컴에서 찍은 것으로 바꿔도 된다."
      if W3H.get("trace_png") else "오른쪽 그림은 리허설 때 그 테스트컴의 추적 화면을 찍어 넣는다."))
steps = [("0", "관찰", "자동", A1), ("1", "일시 조치", "확인", A1), ("2", "설정 변경", "동의", A2), ("3", "시스템 변경", "승인", A2), ("4", "안내만", "실행 안 함", A2)]
TRACE = W3H.get("trace_png")   # 12/9: the station's trace screen, taken on the owner's PC (one Godot round, package 2026.12.09.6)
sp, sw = (0.98, 0.9) if TRACE else (1.12, 1.02)   # with the picture the staircase is narrower so the picture can be wider
for i, (n, name, how, col) in enumerate(steps):
    hh = 1.0 + i * 0.62
    x = 0.6 + i * sp
    b = box(s, x, 6.45 - hh, sw, hh, fill=col, shape=MSO_SHAPE.RECTANGLE)
    text(s, x, 6.45 - hh + 0.12, sw, 0.5, n, size=24, bold=True, color=BG1, align=PP_ALIGN.CENTER)
    text(s, x - 0.04, 6.45 - hh - 0.75, sp, 0.7, [name, [(how, {"size": 12, "color": TX2})]], size=13 if TRACE else 14, bold=True, align=PP_ALIGN.CENTER, anchor=MSO_ANCHOR.BOTTOM)
if TRACE:
    from PIL import Image
    iw, ih = Image.open(TRACE).size
    bx, by, bw_, bh_ = 5.62, 1.75, 7.11, 4.4
    scale = min(bw_ / iw, bh_ / ih)
    pw_, ph_ = iw * scale, ih * scale
    pic = s.shapes.add_picture(TRACE, I(bx + (bw_ - pw_) / 2), I(by), I(pw_), I(ph_))
    pic.name = "추적 화면(테스트컴 Godot 한 바퀴)"
    pic.line.color.theme_color = A2
    pic.line.width = Pt(0.75)
    text(s, bx, by + ph_ + 0.08, bw_, 0.35, W3H.get("trace_caption", "테스트컴의 추적 화면 — Godot 한 바퀴"), size=12, color=TX2, align=PP_ALIGN.CENTER)
else:
    ph = box(s, 6.5, 1.75, 6.23, 4.7, fill=BG2, line=A2, dash=True, name="추적 화면 그림 자리")
    text(s, 6.8, 3.4, 5.63, 1.4, ["추적 화면 그림(또는 20초 영상) 자리", [("리허설 때 테스트컴에서 찍어 넣는다(③+ AI · 웹 칸과 ④ 조치 칸)", {"size": 13, "color": TX2})]],
         size=16, bold=True, color=A2, align=PP_ALIGN.CENTER, anchor=MSO_ANCHOR.MIDDLE, space=6)
new[10] = s

# ---------------- 11. 틀리는 곳과 다음
s = prs.slides.add_slide(CONTENT)
w11 = W3H.get("slide11", "")
page(s, "틀리는 곳과 다음에 할 것", 11,
     "모델: \"문제 없음\" Sonnet 14/21 · Haiku 9/21(p ≈ 0.06) · 웹 찾기: 정답 아는 사람의 한 줄 16/21 · " + (w11 or ""),
     "[목표 시간] 50초 (8:00~8:50)\n\n"
     "정답률은 모두 실험실 가상 머신의 사례입니다. 실제 PC 기록 109건은 정답이 없어 정답률을 내지 않았습니다. "
     "시험용에서 틀린 곳은 모두 개발 때 본 적 없는 종류, Windows 검색 색인과 시스템 파일 검사였습니다 — 새 종류만으로 된 시험용이 다음 일입니다. "
     "엔진은 문제가 없어도 누군가를 냅니다. 지금은 AI 가 거르고, 다음은 엔진이 직접 '근거 없음'을 내게 해 AI 호출을 줄입니다. 테스트컴에서도 엔진이 그 PC 의 안티치트를 1순위로 내고 AI 가 바로잡는 바퀴가 있습니다. "
     "모델을 올려도 범인 맞히기는 같았고, '문제 없음'은 Sonnet 이 더 거르는 방향이었지만 21건이라 경계선입니다 — 그래서 기본은 Haiku 로 두고 엔진의 진단이 약할 때만 상위 모델을 부르겠습니다. "
     "웹 찾기는 사용자의 한 줄이 없으면 0 이었고, 실험의 그 한 줄은 정답을 아는 사람이 썼습니다." + (" " + W3H.get("notes11", "") if W3H.get("notes11") else "") +
     " 증상 창에서 그 한 줄을 받기 쉽게 하겠습니다. 하드웨어 고장은 신호를 넣었지만 실제 고장으로 잰 숫자가 없습니다.\n\n"
     "[근거] E-1 · E-2 · E-3 · E-6 · E-7, H-1 · H-3, G-10.\n[시연 연결] 없음.")
box(s, 0.6, 1.75, 5.95, 4.75)
box(s, 6.78, 1.75, 5.95, 4.75, fill=A5)
text(s, 0.95, 1.95, 5.3, 0.5, "틀리는 곳", size=22, bold=True, color=A3)
text(s, 7.13, 1.95, 5.3, 0.5, "다음", size=22, bold=True, color=A1)
left = ["실제 PC 기록에 정답이 없다(109건)", "문제가 없어도 누군가를 1순위로", "처음 보는 종류 — Windows 작업 0/2", "하드웨어 고장은 실측이 없다"]
right = ["엔진에 \"근거 없음\" 몫 → AI 호출 줄이기", "약할 때만 상위 모델(라우팅)", "\"해결됨 / 아님\"으로 사례 DB 학습", "실제 PC 기록에 정답 붙이기"]
for i, t in enumerate(left):
    yy = 2.75 + i * 0.9
    d = s.shapes.add_shape(MSO_SHAPE.OVAL, I(0.95), I(yy + 0.1), I(0.22), I(0.22))
    d.fill.solid()
    d.fill.fore_color.theme_color = A3
    d.line.fill.background()
    d.shadow.inherit = False
    text(s, 1.35, yy, 5.0, 0.5, t, size=17)
for i, t in enumerate(right):
    yy = 2.75 + i * 0.9
    arrow(s, 7.13, yy + 0.07, w=0.32, h=0.28, color=A1)
    text(s, 7.6, yy, 4.9, 0.5, t, size=17)
new[11] = s

# ---------------- 12. 맺음
s = prs.slides.add_slide(DARK)
page(s, ["기록을 남기고, 규칙으로 좁히고,", "AI 로 다시 보고, 사용자가 고른 만큼만 고친다"], None, None,
     "[목표 시간] 20초 (8:50~9:10)\n\n"
     "사고가 끝난 뒤에는 남아 있는 것만 볼 수 있습니다. 그래서 기록을 남기고, 규칙으로 좁히고, AI 로 다시 보고, 사용자가 고른 만큼만 고칩니다. 감사합니다. 이제 테스트컴으로 가서 보여 드리겠습니다.\n\n"
     "[시연 연결] \"테스트컴으로 가서 보여 드리겠습니다\" → 돌아보기(7절, 1번 한 대 40초: [⏸ 일시정지] → 추적 화면의 ② · ③ · ③+ · ④ · ⑤ 칸 → [▶ 계속]). 이 장을 띄워 둔 채로 간다. 9번의 전원 차단은 질의응답 동안.",
     dark=True)
for i, wd in enumerate(["기록", "규칙", "AI", "동의"]):
    x = 0.6 + i * 3.1
    c = s.shapes.add_shape(MSO_SHAPE.OVAL, I(x), I(2.85), I(0.28), I(0.28))
    c.fill.solid()
    c.fill.fore_color.theme_color = A1
    c.line.fill.background()
    c.shadow.inherit = False
    text(s, x + 0.45, 2.62, 2.4, 0.75, wd, size=34, bold=True, color=BG1)
band(s, 0.6, 4.4, 12.13, h=0.42, pre_frac=0.86, dark=True)
text(s, 0.6, 6.45, 12.13, 0.4, "PC Crash Analyzer · 중앙대학교 캡스톤 7조", size=14, color=A2)
new[12] = s

# ---------------- kept slides: cover (1), dot grid (old 7 -> 9), appendix (old 15-21)
old = list(prs.slides)[:21]
cover, grid = old[0], old[6]
cover.notes_slide.notes_text_frame.text = (
    "[목표 시간] 15초 (0:00~0:15)\n\n"
    "안녕하세요, 캡스톤 7조입니다. 프로그램이 꺼진 뒤에 원인을 찾으려면 꺼지기 전의 기록이 있어야 합니다. 그 기록으로 원인을 짚는 진단 알고리즘을 만들었고, "
    "AI 가 그것을 얼마나 맞히게 되었는지를 실험으로 쟀습니다.\n\n"
    "[시연 연결] 발표 전에 테스트컴의 스테이션을 켜 둔다(7절 — 묶음 2026.12.09.6). 표지에서는 말하지 않는다.")
grid.notes_slide.notes_text_frame.text = (
    "[목표 시간] 50초 (6:30~7:20)\n\n"
    "같은 사고를 가상 PC 에 만들고 세 방법을 걸었습니다 — 증상만 들은 AI, 그 PC 에 깔린 실제 Claude Code, 그리고 제품입니다. 갈리는 곳은 하나, 사고가 끝난 뒤에도 흔적이 남아 있는가입니다. "
    "Windows 가 적어 둔 사고는 Claude Code 도 15건 중 12건을 찾습니다 — 먼저 인정합니다. 기록이 없는 사고는 끝나면 PC 에 남는 것이 없어 21건 중 0 이고, 다섯 번은 Defender 를 지목했습니다. "
    "능력이 아니라 시점입니다 — 느린 중에 물으면 Claude Code 도 6건을 모두 맞힙니다. 제품은 끝난 뒤의 기록으로 Sonnet 35/36, Haiku 36/36 입니다. 개발용 36건입니다.\n\n"
    "[근거] A-4 · A-5 · A-7 · A-8(부록 1 · 2). 점 = 답 하나(Sonnet, 세 번씩).\n"
    "[말할 때] \"Claude Code 는 못 한다\"고 하지 않는다 — \"사고가 끝난 뒤에는 남아 있는 것만 볼 수 있다\".\n[시연 연결] 없음.")
for shp in grid.shapes:
    if shp.name == "장 번호" and shp.has_text_frame and shp.text_frame.paragraphs[0].runs:
        shp.text_frame.paragraphs[0].runs[0].text = "9"
appendix = old[14:21]

# ---------------- order: drop the rest, put everything in place
lst = prs.slides._sldIdLst
ids = list(lst)
by_slide = {id(sl): sid for sl, sid in zip(list(prs.slides), ids)}
keep = [cover, new[2], new[3], new[4], new[5], new[6], new[7], new[8], grid, new[10], new[11], new[12]] + appendix
keep_ids = [by_slide[id(sl)] for sl in keep]
for sid in ids:
    if sid not in keep_ids:
        prs.part.drop_rel(sid.rId)
    lst.remove(sid)
for sid in keep_ids:
    lst.append(sid)
prs.save(OUT)
print("slides:", len(keep_ids))
