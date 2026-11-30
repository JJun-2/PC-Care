"""PC Care 자동 서명·배포 (GitHub Actions 에서 실행).

PC 의 '배포' 기능(PublishService.PublishAsync)과 같은 결과를 만듭니다:
  릴리스 vX.Y.Z  =  PcCare.exe + PcCare_Setup.zip + update.json(서명 포함)
서명: ECDSA P-256 / SHA-256, 메시지 "PcCare|{version}|{SHA256 대문자}", 서명은 r||s(64바이트) base64 (.NET 기본 형식)
안전장치: 서명한 뒤, 이미 설치된 PC 들이 가진 확인용 열쇠(지난 설치 파일의 배포설정)로 검사해서 다르면 배포하지 않음.
"""
import base64, datetime, glob, hashlib, json, os, re, subprocess, sys, tempfile, zipfile
from cryptography.hazmat.primitives import hashes, serialization
from cryptography.hazmat.primitives.asymmetric import ec
from cryptography.hazmat.primitives.asymmetric.utils import decode_dss_signature, encode_dss_signature

REPO = os.environ["REPO"]
DIST = "pccare-배포설정.json"
AUTHOR = "Made By J"


def sh(*args, check=True):
    print("+", " ".join(args), flush=True)
    return subprocess.run(args, check=check, capture_output=True, text=True)


def ver_tuple(v):
    return tuple(int(x) for x in v.split("."))


def stop(msg, delete_branch=False):
    print(msg, flush=True)
    if delete_branch:
        sh("git", "push", "origin", "--delete", "upload", check=False)
    sys.exit(0)


def notes_between(md, frm, to):
    """CHANGELOG.md 에서 frm 보다 높고 to 이하인 버전들 (최신이 위) — ChangeNotes.Between 과 같음"""
    md = md.replace("\r\n", "\n")
    heads = list(re.finditer(r"^##\s*v?(\d+\.\d+(?:\.\d+)?)[^\n]*$", md, re.M))
    out = []
    for i, m in enumerate(heads):
        try:
            v = ver_tuple(m.group(1))
        except ValueError:
            continue
        end = heads[i + 1].start() if i + 1 < len(heads) else len(md)
        if (frm is None or v > ver_tuple(frm)) and v <= ver_tuple(to):
            out.append((v, m.group(0).lstrip("# ").strip(), md[m.end():end].strip("\n ")))
    out.sort(key=lambda x: x[0], reverse=True)
    if frm is None:
        out = [x for x in out if x[0] == ver_tuple(to)]
    return "\n\n".join(t + "\n" + b for _, t, b in out[:12]).strip()


def main():
    key_b64 = os.environ.get("PCCARE_SIGN_KEY", "").strip()
    if not key_b64:
        stop("PCCARE_SIGN_KEY 가 없습니다. 저장소 Settings > Secrets and variables > Actions 에 넣어야 GitHub 에서 서명합니다. "
             "(그 전까지는 배포용 PC 가 upload 브랜치를 확인해서 배포합니다)")

    zips = sorted(glob.glob("PcCare_v*.zip"), key=lambda f: ver_tuple(re.search(r"v(\d+(?:\.\d+)+)", f).group(1)), reverse=True)
    if not zips:
        stop("upload 브랜치에 PcCare_vX.Y.Z.zip 이 없습니다.")
    src = zips[0]
    version = re.search(r"v(\d+(?:\.\d+)+)", src).group(1)
    tag = "v" + version
    print(f"배포할 파일: {src} → {tag}")

    # 이미 배포된 버전보다 높아야 함
    latest = sh("gh", "release", "view", "--repo", REPO, "--json", "tagName", "-q", ".tagName", check=False).stdout.strip()
    prev = latest[1:] if latest.startswith("v") else None
    if prev and ver_tuple(version) <= ver_tuple(prev):
        stop(f"{tag} 는 이미 배포된 {latest} 보다 높지 않아 건너뜀 (브랜치 정리)", delete_branch=True)

    work = tempfile.mkdtemp()
    with zipfile.ZipFile(src) as z:
        names = z.namelist()
        exe_name = next((n for n in names if n.endswith("/PcCare.exe") or n == "PcCare.exe"), None)
        if not exe_name:
            stop("zip 안에 PcCare.exe 가 없습니다.")
        exe = os.path.join(work, "PcCare.exe")
        with open(exe, "wb") as f:
            f.write(z.read(exe_name))
        cl = next((n for n in names if n.endswith("CHANGELOG.md") and "소스코드" not in n), None)
        changelog = z.read(cl).decode("utf-8-sig") if cl else ""
    if changelog and not re.search(r"^##\s*v?" + re.escape(version) + r"\b", changelog, re.M):
        stop(f"zip 의 CHANGELOG 에 {tag} 가 없습니다. 파일 이름과 버전이 맞는지 확인하세요.")

    sha = hashlib.sha256(open(exe, "rb").read()).hexdigest().upper()
    msg = f"PcCare|{version}|{sha}".encode("utf-8")
    key = serialization.load_der_private_key(base64.b64decode(key_b64), password=None)
    r, s = decode_dss_signature(key.sign(msg, ec.ECDSA(hashes.SHA256())))
    sig = base64.b64encode(r.to_bytes(32, "big") + s.to_bytes(32, "big")).decode()

    # 지난 설치 파일: 설치된 PC 들이 가진 확인용 열쇠로 검사 + 새 설치 파일의 틀로 씀
    old_setup = os.path.join(work, "old_setup.zip")
    pub_b64 = None
    if latest:
        sh("gh", "release", "download", latest, "--repo", REPO, "--pattern", "PcCare_Setup.zip", "--output", old_setup, check=False)
    if os.path.exists(old_setup):
        with zipfile.ZipFile(old_setup) as z:
            dn = next((n for n in z.namelist() if n.endswith(DIST)), None)
            if dn:
                pub_b64 = json.loads(z.read(dn).decode("utf-8-sig")).get("publicKey")
    if not pub_b64:
        stop("지난 설치 파일에서 확인용 열쇠를 찾지 못해 배포하지 않습니다 (안전장치).")
    pub = serialization.load_der_public_key(base64.b64decode(pub_b64))
    try:
        pub.verify(encode_dss_signature(r, s), msg, ec.ECDSA(hashes.SHA256()))
    except Exception:
        stop("PCCARE_SIGN_KEY 가 설치된 PC 들의 확인용 열쇠와 짝이 아닙니다. 배포하지 않습니다 (브랜치는 남겨 둠 — 배포용 PC 가 처리할 수 있음).")
    fp = hashlib.sha256(base64.b64decode(pub_b64)).hexdigest().upper()
    print("서명 확인 OK · 확인용 열쇠 지문", "-".join(fp[i:i + 4] for i in range(0, 16, 4)))

    # 새 설치 파일: 지난 설치 파일에서 PcCare.exe 만 바꿈 (배포설정·안내문은 그대로)
    setup = os.path.join(work, "PcCare_Setup.zip")
    with zipfile.ZipFile(old_setup) as zin, zipfile.ZipFile(setup, "w", zipfile.ZIP_DEFLATED) as zout:
        for it in zin.infolist():
            if it.filename.endswith("PcCare.exe"):
                zout.write(exe, it.filename)
            else:
                zout.writestr(it, zin.read(it.filename))

    notes = notes_between(changelog, prev, version) if changelog else ""
    kst = datetime.datetime.now(datetime.timezone(datetime.timedelta(hours=9)))
    feed = {
        "version": version,
        "url": f"https://github.com/{REPO}/releases/download/{tag}/PcCare.exe",
        "sha256": sha,
        "notes": notes,
        "signature": sig,
        "published": kst.strftime("%Y-%m-%d %H:%M"),
    }
    feed_path = os.path.join(work, "update.json")
    with open(feed_path, "w", encoding="utf-8") as f:
        json.dump(feed, f, ensure_ascii=False, indent=2)
    body = re.sub(r"^(v\d+\.\d+(?:\.\d+)?[^\n]*)$", r"### \1", notes, flags=re.M) if notes else f"PC Care {tag} ({AUTHOR})"
    body += f"\n\n— {AUTHOR}"
    notes_path = os.path.join(work, "notes.md")
    open(notes_path, "w", encoding="utf-8").write(body)

    # 초안으로 다 올린 뒤 공개 (올리는 동안 update.json 이 비지 않게)
    sh("gh", "release", "create", tag, "--repo", REPO, "--draft", "--title", f"PC Care {tag}", "--notes-file", notes_path,
       exe, setup, feed_path)
    sh("gh", "release", "edit", tag, "--repo", REPO, "--draft=false", "--latest")
    print(f"{tag} 배포 완료: https://github.com/{REPO}/releases/tag/{tag}")
    sh("git", "push", "origin", "--delete", "upload", check=False)


if __name__ == "__main__":
    main()
