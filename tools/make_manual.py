"""UI/Help.cs 의 사용 설명서 항목(Help.Manual)을 읽어 사용설명서.txt 를 새로 만듭니다. 릴리스마다 실행."""
import re, sys, textwrap, datetime
root = sys.argv[1] if len(sys.argv) > 1 else "."
ver = re.search(r"<Version>([^<]+)</Version>", open(f"{root}/PcCare.csproj", encoding="utf-8").read()).group(1)
src = open(f"{root}/UI/Help.cs", encoding="utf-8").read()
start = src.index("public static readonly Section[] Manual")
body = src[start:src.index("};", start)]
secs = re.findall(r'new\("([^"]+)",\s*"""(.*?)"""(?:,\s*"([^"]*)")?\)', body, re.S)
out = [f"PC Care v{ver} 사용 설명서 - Made By J", f"({datetime.date.today():%Y-%m-%d} 기준, 프로그램 안 설명서와 같은 내용)", "",
       "★ 그림이 들어간 설명서: 프로그램에서 F1 → '그림 설명서 만들기' (이 PC 의 실제 화면 + 버튼 번호 설명).",
       "  업데이트하면 '문서\\PC Care 설명서\\PcCare_그림설명서.html' 이 새 화면으로 자동으로 다시 만들어집니다.", "",
       "목차"]
out += [f"  {i+1}. {t}" for i, (t, _, _) in enumerate(secs)]
for i, (t, b, _) in enumerate(secs):
    out += ["", "=" * 60, f"{i+1}. {t}", "=" * 60, textwrap.dedent(b).strip()]
open(sys.argv[2] if len(sys.argv) > 2 else f"{root}/사용설명서.txt", "w", encoding="utf-8").write("\n".join(out) + "\n")
print(f"{len(secs)}개 항목, v{ver}")
