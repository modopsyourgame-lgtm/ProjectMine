namespace ProjectMine.World
{
    /// <summary>안내 문구용 조사. "레일가 있는 칸" 같은 문장을 막는다 — 받침이 있으면 이, 없으면 가.</summary>
    public static class Korean
    {
        /// <summary>word + 이/가. 마지막 글자가 한글 음절('가'~'힣')이면 받침(종성) 유무로 고른다.</summary>
        public static string Subject(string word)
        {
            if (string.IsNullOrEmpty(word)) return word;
            char last = word[word.Length - 1];
            bool hangul = last >= '가' && last <= '힣';
            bool batchim = hangul && (last - '가') % 28 != 0;
            return word + (batchim ? "이" : "가");
        }
    }
}
