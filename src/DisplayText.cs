using System.Text.RegularExpressions;

static class DisplayText
{
    // Keep surrounding punctuation and avoid matching fragments of unrelated words.
    static readonly Regex slur = new(
        @"(?<![\p{L}\p{N}])n
          (?:
            [i1!ıíìîï]+[gq9*]+(?:[a@4]+h*|u+h*|a+r+|h+a+)
            |[i1!ıíìîï]+[gq9*k]{2,}[e3]+r+
            |[i1!ıíìîï]+k{2,}(?:a+|ah+|uh+)
            |[gq]+a+
            |[i1!ıíìîï]+g+
            |[i1!ıíìîï]*[*]+(?:a|e?r)
            |[._-]*[i1!ıíìîï]+(?:[._-]+[gq9])+[._-]*(?:a|e[._-]*r)
          )
          (?:['’]?[sz])?(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace);

    public static string Mask(string value) => slur.Replace(value, match =>
        match.Value[0] + new string('*', match.Length - 2) + match.Value[^1]);
}
