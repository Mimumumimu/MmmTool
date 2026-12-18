#!/usr/bin/env python3
"""Kiro CLI の会話履歴を選んで削除する。WSL・Linux 版。

Remove-KiroSession.ps1 (Windows 版)と同じ流れ・同じ操作にしている。直すときは両方を直す。

ターミナル内で完結し、別ウィンドウは出さない。
  1. 作業フォルダの一覧から選ぶ
  2. 選んだフォルダ内のセッションを選ぶ
  3. 確認のうえ、削除 → 2 に戻る (q で終了するまで繰り返せる)

一覧の取得と削除は、kiro-cli で行う。
  - V2 (旧方式)の一覧と削除は、公式コマンド (chat --list-sessions / --delete-session)。
    V2 の子は、~/.kiro/sessions/cli/<ID>.json の parent_session_id で親を判断する。
  - V3 (新方式)の一覧は、kiro-cli acp --agent-engine v3 の session/list (JSON-RPC 2.0)で取る。
    chat --list-sessions には V3 が出ない。子は、親ごとに filter.subagentOf (Kiro の内部の仕様)を付けて取る。
    削除は、V2 と同じ chat --delete-session。
Kiro の削除は戻せない。ごみ箱へは送らない。

親子の扱い:
  - サブエージェントの会話 (子)は、親の下に「└」で並べる。親には「(子 N 件)」と付ける。
  - 子だけを選べば、子だけを消す。親を選ぶと、子も一緒に消す。
  - V3 は、親を消すと Kiro が子も消すので、子には --delete-session を呼ばず、消し残しのファイルの片付けだけをする。
    V2 は、親を消しても子が残るので、子にも --delete-session を呼ぶ。

操作: ↑↓ 移動 / Space 選択・解除 / Tab 選択・解除して下へ (Shift+Tab は上へ) / a 全選択・全解除 / Enter 決定 (未選択ならカーソル行)
      Backspace Esc 1 つ前に戻る / q 終了
入力がリダイレクトされている場合は番号入力 (例: 1,3,5-7 / a / b=戻る / q=終了)になる。

--all を付けると手順 2 を省略し、選んだフォルダの全セッションを対象にする。
--what-if を付けると、削除せず対象を表示するだけ。
V3 で開いている会話 (~/.kiro/session-leases/<ID>.lease がある)は、一覧に「[開いています]」と出し、削除の対象から外す。
開いている親の子も、開いているものとして扱う。V2 は開いているかを判定できないので、先に閉じておく。
"""

import argparse
import contextlib
import datetime
import json
import os
import re
import select
import shutil
import subprocess
import sys
import time
import unicodedata

# 画面部品は同じフォルダの session_menu.py (出力フォルダに __pycache__ を作らない)
sys.dont_write_bytecode = True
from session_menu import GREEN, RESET, YELLOW, read_selection, spinner  # noqa: E402

KIRO_TIMEOUT_SECONDS = 60


def kiro_home():
    return os.environ.get("KIRO_HOME") or os.path.join(os.path.expanduser("~"), ".kiro")


def session_directory():
    """公式の削除コマンドが消し残す <id>.history / <id>.lock を探すフォルダ。V2 の <id>.json (親の ID)もここにある"""
    return os.path.join(kiro_home(), "sessions", "cli")


def lease_directory():
    """V3 で開いている会話の <id>.lease があるフォルダ"""
    return os.path.join(kiro_home(), "session-leases")


def is_safe_id(session_id):
    """ID はファイル名に使うので、英数字・ハイフン・アンダースコアだけを受け付ける"""
    return re.fullmatch(r"[0-9A-Za-z_-]+", session_id) is not None


def run_kiro(kiro_args):
    """kiro-cli を動かして標準出力を返す。エラー出力は捨てる (結果は一覧の取り直しで確かめる)

    呼び出し側が、スピナーで包む。kiro-cli は応答に時間がかかり、何も出さないと止まって見えるため。
    """
    result = subprocess.run(
        ["kiro-cli", *kiro_args],
        stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
        encoding="utf-8", errors="replace", timeout=KIRO_TIMEOUT_SECONDS)
    return result.stdout


class AcpClient:
    """kiro-cli acp (V3 の会話を扱う入口)と、標準入出力で 1 行 1 件の JSON-RPC 2.0 をやり取りする"""

    def __init__(self):
        self._process = subprocess.Popen(
            ["kiro-cli", "acp", "--agent-engine", "v3"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, bufsize=0)
        self._buffer = b""
        self._next_id = 1

    def __enter__(self):
        return self

    def __exit__(self, *args):
        self.close()

    def close(self):
        """プロセスを終わらせる"""
        process = self._process
        with contextlib.suppress(OSError):
            process.stdin.close()
        process.terminate()
        try:
            process.wait(timeout=5)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait()
        process.stdout.close()

    def call(self, method, params):
        """要求を 1 件送って、同じ id の応答の result を返す。通知と、Kiro から来る要求は読み捨てる"""
        request_id = self._next_id
        self._next_id += 1
        line = json.dumps({"jsonrpc": "2.0", "id": request_id, "method": method, "params": params}) + "\n"
        try:
            self._process.stdin.write(line.encode("utf-8"))
        except OSError:
            raise SystemExit("kiro-cli acp に要求を送れませんでした。")

        deadline = time.monotonic() + KIRO_TIMEOUT_SECONDS
        while True:
            try:
                message = json.loads(self._read_line(deadline))
            except ValueError:
                continue
            if not isinstance(message, dict) or message.get("id") != request_id or "method" in message:
                continue
            if "error" in message:
                raise SystemExit(f"kiro-cli acp が {method} でエラーを返しました: {message['error']}")
            return message.get("result") or {}

    def _read_line(self, deadline):
        fd = self._process.stdout.fileno()
        while b"\n" not in self._buffer:
            remain = deadline - time.monotonic()
            if remain <= 0:
                raise subprocess.TimeoutExpired("kiro-cli acp", KIRO_TIMEOUT_SECONDS)
            ready, _, _ = select.select([fd], [], [], remain)
            if not ready:
                continue
            chunk = os.read(fd, 65536)
            if not chunk:
                raise SystemExit("kiro-cli acp が途中で終了しました。")
            self._buffer += chunk
        line, _, self._buffer = self._buffer.partition(b"\n")
        return line.decode("utf-8", errors="replace")


def parse_time(value):
    """更新日時 (ISO 8601 の文字列、またはエポックからの秒・ミリ秒)をローカル時刻にする"""
    if value is None:
        return datetime.datetime.fromtimestamp(0, datetime.timezone.utc).astimezone()
    if isinstance(value, (int, float)):
        seconds = value / 1000 if value > 1e11 else value
        return datetime.datetime.fromtimestamp(seconds, datetime.timezone.utc).astimezone()
    text = str(value).replace("Z", "+00:00")
    # 小数点以下は 6 桁まで (fromisoformat の制限)
    text = re.sub(r"(\.\d{6})\d+", r"\1", text)
    parsed = datetime.datetime.fromisoformat(text)
    if parsed.tzinfo is None:
        parsed = parsed.replace(tzinfo=datetime.timezone.utc)
    return parsed.astimezone()


def format_title(title):
    """タイトルを 1 行にして 60 文字で切り詰める"""
    text = re.sub(r"\s+", " ", str(title or "")).strip()
    if not text:
        return "(タイトルなし)"
    return text[:60] + "…" if len(text) > 60 else text


def make_session(session_id, cwd, updated_at, title, source, parent):
    return {
        "id": str(session_id),
        "updated": parse_time(updated_at),
        "title": format_title(title),
        "cwd": cwd or "(cwd 不明)",
        "source": source,   # v2 / v3
        "parent": parent,   # 親の ID (親が無ければ None)
        "open": False,
        "children": [],
    }


def read_v2_parent_id(session_id):
    """V2 の子は、~/.kiro/sessions/cli/<ID>.json の parent_session_id が親の ID"""
    if not is_safe_id(session_id):
        return None
    try:
        with open(os.path.join(session_directory(), f"{session_id}.json"), encoding="utf-8") as f:
            parent = json.load(f).get("parent_session_id")
    except (OSError, ValueError, AttributeError):
        return None
    return str(parent) if parent else None


def fetch_v2_sessions():
    """V2 のセッションを、公式コマンドの一覧から取る"""
    text = run_kiro(["chat", "--list-sessions", "--all-cwds", "--format", "json"])
    match = re.search(r"[\[{]", text)
    if not match:
        return []
    try:
        data = json.loads(text[match.start():])
    except ValueError:
        raise SystemExit(f"セッション一覧を読み取れません。kiro-cli の出力: {text}")
    if isinstance(data, dict):
        data = [data]

    return [
        make_session(s["sessionId"], entry.get("cwd"), s.get("updatedAt"), s.get("title"), "v2",
                     read_v2_parent_id(str(s["sessionId"])))
        for entry in data
        for s in entry.get("sessions") or [] if s.get("sessionId")
    ]


def list_acp_sessions(acp, filter_params):
    """acp の session/list を、nextCursor が返らなくなるまで繰り返して、セッションを全部返す"""
    items = []
    cursor = None
    while True:
        params = dict(filter_params)
        if cursor:
            params["cursor"] = cursor
        result = acp.call("session/list", params)
        items += result.get("sessions") or []
        cursor = result.get("nextCursor")
        if not cursor:
            return items


def fetch_v3_sessions():
    """V3 のセッションを、acp から取る。親は全作業フォルダ分が返り、子は親ごとに filter.subagentOf で取る"""
    sessions = []
    try:
        with AcpClient() as acp:
            acp.call("initialize", {"protocolVersion": 1, "clientCapabilities": {}})
            for p in list_acp_sessions(acp, {}):
                if not p.get("sessionId"):
                    continue
                parent_id = str(p["sessionId"])
                sessions.append(make_session(parent_id, p.get("cwd"), p.get("updatedAt"), p.get("title"), "v3", None))
                # filter.subagentOf は Kiro の内部の仕様で、公式の説明は無い。取れないときは、ここで止めて分かるエラーを出す
                for c in list_acp_sessions(acp, {"_meta": {"kiro": {"filter": {"subagentOf": parent_id}}}}):
                    if c.get("sessionId"):
                        sessions.append(make_session(
                            c["sessionId"], c.get("cwd") or p.get("cwd"), c.get("updatedAt"), c.get("title"), "v3", parent_id))
    except OSError as e:
        raise SystemExit(f"kiro-cli acp を起動できません: {e}")
    for s in sessions:
        s["open"] = is_safe_id(s["id"]) and os.path.isfile(os.path.join(lease_directory(), f"{s['id']}.lease"))
    return sessions


def get_groups(message="セッション一覧を読み込んでいます…"):
    """全作業フォルダのセッションを、フォルダごとにまとめて新しい順に返す。子は親にぶら下げる"""
    # Kiro の保存先が無ければ、会話データは無い (kiro-cli を動かさず、保存先も作らせない)
    if not os.path.isdir(kiro_home()):
        return []

    with spinner(message):
        # 同じ ID は V3 を優先する (V2 の一覧に V3 が混ざっても、重ならないように)
        by_id = {s["id"]: s for s in fetch_v2_sessions()}
        by_id.update({s["id"]: s for s in fetch_v3_sessions()})

    def root_of(session):
        # 孫がいても、いちばん上の親にまとめる (輪になっていても止まるように、たどる回数を数える)
        for _ in range(len(by_id)):
            parent = by_id.get(session["parent"]) if session["parent"] else None
            if parent is None:
                return session
            session = parent
        return session

    tops = []
    for s in by_id.values():
        root = root_of(s)
        if root is s:
            tops.append(s)
        else:
            root["children"].append(s)

    for top in tops:
        top["children"].sort(key=lambda c: c["updated"], reverse=True)
        # 開いている親の子は、開いているもの。子が開いている親は、子ごと消してしまうので、開いているもの
        if top["open"]:
            for child in top["children"]:
                child["open"] = True
        elif any(c["open"] for c in top["children"]):
            top["open"] = True

    groups = {}
    for top in tops:
        group = groups.setdefault(top["cwd"], {"name": top["cwd"], "count": 0, "last": top["updated"], "sessions": []})
        group["count"] += 1 + len(top["children"])
        group["last"] = max(group["last"], top["updated"])
        group["sessions"].append(top)
    for group in groups.values():
        group["sessions"].sort(key=lambda s: s["updated"], reverse=True)
    return sorted(groups.values(), key=lambda g: g["last"], reverse=True)


def get_rows(groups):
    """選ぶ画面の行。親を新しい順に並べ、各親のすぐ下に子を並べる"""
    tops = sorted((s for g in groups for s in g["sessions"]), key=lambda s: s["updated"], reverse=True)
    rows = []
    for top in tops:
        rows.append({"kind": "parent", "session": top})
        rows.extend({"kind": "child", "session": child} for child in top["children"])
    return rows


def format_time(value):
    return value.strftime("%Y-%m-%d %H:%M")


def format_row(row, multi):
    s = row["session"]
    if row["kind"] == "child":
        text = f"  └ {format_time(s['updated'])} | {s['title']}"
    else:
        text = f"{format_time(s['updated'])} | {s['title']}"
        if s["children"]:
            text += f" (子 {len(s['children'])} 件)"
    if s["open"]:
        text += " [開いています]"
    if multi and row["kind"] == "parent":
        text += f"  [{s['cwd']}]"
    return text


def expand_targets(rows):
    """選んだ行から、削除する対象を作る。親を選ぶと子も入れる。開いているものは、対象から外して別に返す"""
    seen = set()
    targets = []
    excluded = []
    for row in rows:
        s = row["session"]
        for t in [s, *s["children"]] if row["kind"] == "parent" else [s]:
            if t["id"] in seen:
                continue
            seen.add(t["id"])
            (excluded if t["open"] else targets).append(t)
    return targets, excluded


def format_target(target, in_targets):
    """確認の一覧の 1 行。親も一緒に消える子は、字下げして「└」を付ける"""
    indent = "└ " if target["parent"] in in_targets else ""
    return f"  {indent}{format_time(target['updated'])} | {target['title']}"


def remove_session(session, call_kiro, message):
    """call_kiro が False の子 (V3 で親と一緒に消える)は、Kiro の削除を呼ばず、消し残しの片付けだけをする"""
    if not is_safe_id(session["id"]):
        return
    if call_kiro:
        # v3 のセッションは、削除できていても「見つからない」というエラーが出るので、結果は呼び出し側が一覧の取り直しで確かめる
        with spinner(message):
            run_kiro(["chat", "--delete-session", session["id"]])
    for ext in ("history", "lock"):
        path = os.path.join(session_directory(), f"{session['id']}.{ext}")
        if os.path.isfile(path):
            os.remove(path)


def main():
    parser = argparse.ArgumentParser(description="Kiro CLI の会話履歴を選んで削除する")
    parser.add_argument("--all", action="store_true", help="選んだフォルダの全セッションを対象にする")
    parser.add_argument("--what-if", action="store_true", help="削除せず対象を表示するだけ")
    args = parser.parse_args()

    if shutil.which("kiro-cli") is None:
        print("kiro-cli が見つかりません。")
        return

    # 画面の流れ: 1 作業フォルダ選択 → 2 セッション選択 → 3 確認・削除 → 2 へ
    step = 1
    picked_groups = []
    rows = []
    picked_rows = []

    while True:
        if step == 1:
            groups = get_groups()
            if not groups:
                print("履歴がありません。")
                return

            action, picked = read_selection(
                groups,
                lambda g: f"{format_time(g['last'])} | {g['count']:3} 件 | {g['name']}",
                "作業フォルダを選択", "終了")
            if action != "ok":
                print("終了しました。")
                return

            picked_groups = picked
            rows = get_rows(picked_groups)
            step = 2
        elif step == 2:
            if args.all:
                picked_rows = rows
                step = 3
                continue

            multi = len(picked_groups) > 1
            action, picked = read_selection(
                rows, lambda r: format_row(r, multi), "削除するセッションを選択", "戻る")
            if action == "quit":
                print("終了しました。")
                return
            if action == "back":
                step = 1
                continue

            picked_rows = picked
            step = 3
        else:
            targets, excluded = expand_targets(picked_rows)
            print()
            if excluded:
                print(f"{YELLOW}開いているため、{len(excluded)} 件を対象から外しました。{RESET}")
                for e in excluded:
                    print(f"  {format_time(e['updated'])} | {e['title']}")
            if not targets:
                print("削除できるセッションがありません。")
                step = 1 if args.all else 2
                print()
                continue

            target_ids = {t["id"] for t in targets}
            print(f"{len(targets)} 件を削除します。戻せません。")
            for target in targets:
                print(format_target(target, target_ids))

            if args.what_if:
                print("(--what-if のため削除しません)")
                step = 1 if args.all else 2
                continue
            try:
                answer = input("実行しますか？ (y/N) ")
            except EOFError:
                answer = ""
            if re.match(r"[yY]", unicodedata.normalize("NFKC", answer)):
                for n, target in enumerate(targets, 1):
                    # V3 の子は、親を消すと Kiro が一緒に消す。親も対象なら、Kiro の削除は呼ばない
                    call_kiro = not (target["source"] == "v3" and target["parent"] in target_ids)
                    remove_session(
                        target, call_kiro,
                        f"削除しています ({n}/{len(targets)}) {format_time(target['updated'])} | {target['title']}")

                # 一覧を取り直して、消えたかを確かめる。同じフォルダのセッション選択へ戻る (残りが 1 件も無ければフォルダ選択へ)
                groups = get_groups("削除できたかを確かめています…")
                remain_ids = {s["id"] for g in groups for top in g["sessions"] for s in [top, *top["children"]]}
                failed = [t for t in targets if t["id"] in remain_ids]
                if failed:
                    print(f"{YELLOW}{len(failed)} 件を削除できませんでした。Kiro で開いていないか確認してください。{RESET}")
                    for target in failed:
                        print(f"  {format_time(target['updated'])} | {target['title']}")
                if len(failed) < len(targets):
                    print(f"{GREEN}完了しました。{RESET}")

                names = {g["name"] for g in picked_groups}
                picked_groups = [g for g in groups if g["name"] in names]
                rows = get_rows(picked_groups) if picked_groups else []
                step = 2 if rows and not args.all else 1
            else:
                print("取りやめました。")
                step = 1 if args.all else 2
            print()


if __name__ == "__main__":
    try:
        main()
    except KeyboardInterrupt:
        # 番号入力・確認の途中の Ctrl+C
        print()
        print("終了しました。")
    except subprocess.TimeoutExpired:
        print(f"kiro-cli が {KIRO_TIMEOUT_SECONDS} 秒以内に応答しませんでした。")
