# -*- coding: utf-8 -*-
"""
Unity 테스트 결과 xml(NUnit 3 형식, -testResults 로 받은 파일)에서 실패한 테스트만 뽑아 사람이 읽기 좋은
텍스트로 저장한다. 수백 개 중 몇 개가 실패했는지 xml을 직접 읽는 대신 이걸로 본다.

사용법:
    python Tools/extract-test-failures.py <results.xml> [출력.txt]

    출력 경로를 안 주면 <results.xml>과 같은 폴더에 <이름>-failures.txt 로 쓴다.
    표준출력에도 요약(총 개수/실패 개수)을 한 줄 찍는다.
"""
import sys
import io
import os
# 이 xml은 항상 같은 컴퓨터의 Unity 배치모드가 방금 만든 결과 파일이다(외부/네트워크 입력이 아니다) —
# 신뢰 경계 밖 데이터를 받지 않으므로 표준 라이브러리 파서를 그대로 쓴다.
import xml.etree.ElementTree as ET


def main():
    if len(sys.argv) < 2:
        print("usage: python extract-test-failures.py <results.xml> [output.txt]", file=sys.stderr)
        return 1

    results_path = sys.argv[1]
    if len(sys.argv) >= 3:
        out_path = sys.argv[2]
    else:
        base, _ = os.path.splitext(results_path)
        out_path = base + "-failures.txt"

    root = ET.parse(results_path).getroot()

    total = 0
    failed = []
    for tc in root.iter("test-case"):
        total += 1
        if tc.get("result") == "Passed":
            continue
        failed.append(tc)

    with io.open(out_path, "w", encoding="utf-8") as out:
        for tc in failed:
            out.write("===== %s (%s)\n" % (tc.get("name"), tc.get("result")))
            fail = tc.find("failure")
            if fail is not None:
                msg = fail.find("message")
                st = fail.find("stack-trace")
                if msg is not None and msg.text:
                    out.write("--- message ---\n" + msg.text.strip() + "\n")
                if st is not None and st.text:
                    out.write("--- stack ---\n" + st.text.strip()[:2000] + "\n")
            out.write("\n")

    print("total=%d failed=%d -> %s" % (total, len(failed), out_path))
    return 0


if __name__ == "__main__":
    sys.exit(main())
