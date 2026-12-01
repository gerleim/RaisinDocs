using System.Text;
using TextMateSharp.Grammars;
using TextMateSharp.Registry;
using TextMateSharp.Themes;

namespace RaisinDocs;

public readonly record struct SyntaxToken(int Start, int Length, int ForegroundArgb);

/// <remarks>
/// The TextMate engine is built on first use, not in the constructor. Building it parses the
/// grammar index and the theme - 53 ms measured - and a document without a fenced code block
/// never needs it, yet DocsCanvas creates its highlighter before the first paint.
///
/// With <see cref="TokensReady"/> set, first-time work also leaves the UI thread. The first block
/// of each language goes to a background worker: its grammar loads and its regexes compile there,
/// 12 ms and 75 ms on a first C# block. Tokenize returns null meanwhile, so the block draws in
/// the plain code colour and turns coloured when the worker reports. Colours change no width,
/// so that costs a repaint, never a reflow. Once a language has been through the worker it is
/// tokenized synchronously again: the expensive part was the first time, and going through the
/// worker on every keystroke would flash the edited line uncoloured.
/// </remarks>
internal class SyntaxHighlighter
{
    // The engine. It and every call into TextMate are under _engineLock: the grammars are not
    // thread-safe, and in background mode the worker and the UI thread both reach them.
    private readonly object _engineLock = new();
    private RegistryOptions? _options;
    private Registry? _registry;
    private Theme? _theme;
    private int _engineGeneration = -1;
    private readonly Dictionary<string, IGrammar?> _grammarCache = new();

    // What the UI thread and the worker share, under _stateLock. It is held for dictionary work
    // only, never across a TextMate call, so the UI thread never waits behind a tokenisation.
    private readonly object _stateLock = new();
    private ThemeName _themeName;
    private int _generation;   // bumped by SetTheme; work begun before that is thrown away
    private readonly HashSet<string> _warmLanguages = new();
    private readonly Queue<WorkItem> _queue = new();
    private readonly HashSet<string> _queuedKeys = new();
    private bool _workerRunning;

    private sealed record WorkItem(string Key, string Language, string[] Lines, int Generation);

    public SyntaxHighlighter(ThemeName themeName)
    {
        _themeName = themeName;
    }

    /// <summary>
    /// Raised on the worker thread once background tokenisation has produced tokens that an
    /// earlier <see cref="Tokenize"/> call returned null for. Parsing again picks them up.
    /// </summary>
    /// <remarks>
    /// Setting it is what turns background mode on. Left null, every call is synchronous, which
    /// is what the parser tests and anything else that needs finished colours at once rely on.
    /// </remarks>
    public Action? TokensReady { get; set; }

    internal bool IsEngineBuilt
    {
        get { lock (_engineLock) return _registry != null; }
    }

    public void SetTheme(ThemeName themeName)
    {
        lock (_stateLock)
        {
            _themeName = themeName;
            _generation++;         // the engine rebuilds on next use
            _tokenCache.Clear();   // tokens carry resolved colours, so a new theme invalidates them
            _warmLanguages.Clear();   // and the new engine compiles every grammar afresh
            _queue.Clear();
            _queuedKeys.Clear();
        }
    }

    /// <summary>
    /// Tokens for one fenced code block, cached on its language and its own text.
    /// </summary>
    /// <remarks>
    /// ApplySyntaxHighlighting re-tokenises every fenced block in the document on every parse,
    /// and InvalidateLayout drops the parse on every keystroke. On a 1119-block document with
    /// 19 code blocks that measured 68.7 ms a character against 5.4 with no highlighter at all
    /// - 81% of what a keystroke cost, paid whether or not the caret was anywhere near code.
    ///
    /// A block's tokens depend only on its language and its own lines, because TextMate's rule
    /// stack is reset per block and nothing outside it can reach in. Keying on exactly that
    /// makes the cache content-addressed, which is why it cannot go stale: an edited block is a
    /// different key, not a wrong hit.
    /// </remarks>
    private readonly Dictionary<string, List<SyntaxToken>[]> _tokenCache = new();

    /// <summary>Entries kept before the cache is dropped wholesale.</summary>
    /// <remarks>
    /// Typing inside a code block mints a key per keystroke, so this has to be bounded.
    /// Cleared rather than evicted one at a time: the cap sits far above the number of code
    /// blocks in a document, so a clear only follows a long editing run, and it costs a single
    /// re-tokenised parse.
    /// </remarks>
    private const int TokenCacheLimit = 256;

    /// <returns>
    /// Null when the language has no grammar, and in background mode also when the tokens are
    /// still being worked out; <see cref="TokensReady"/> follows in that case.
    /// </returns>
    public List<SyntaxToken>[]? Tokenize(string language, IReadOnlyList<string> lines)
    {
        string key = BuildCacheKey(language, lines);
        bool background = TokensReady != null;
        int generation;
        ThemeName themeName;
        lock (_stateLock)
        {
            if (_tokenCache.TryGetValue(key, out var hit)) return hit;
            generation = _generation;
            themeName = _themeName;
            if (background && !_warmLanguages.Contains(language))
            {
                Enqueue(new WorkItem(key, language, lines.ToArray(), generation));
                return null;
            }
        }

        // A warm language, or synchronous mode. In background mode the worker may hold the
        // engine for another language's first block; queue behind it rather than wait.
        if (background)
        {
            if (!Monitor.TryEnter(_engineLock))
            {
                lock (_stateLock)
                    Enqueue(new WorkItem(key, language, lines.ToArray(), generation));
                return null;
            }
        }
        else
        {
            Monitor.Enter(_engineLock);
        }

        List<SyntaxToken>[]? tokens;
        try
        {
            EnsureEngine(generation, themeName);
            tokens = TokenizeCore(language, lines);
        }
        finally
        {
            Monitor.Exit(_engineLock);
        }
        if (tokens == null) return null;   // no grammar; GetGrammar caches that lookup itself

        lock (_stateLock)
        {
            if (generation == _generation)
                Store(key, tokens);
        }
        return tokens;
    }

    /// <summary>Caller holds _engineLock.</summary>
    private void EnsureEngine(int generation, ThemeName themeName)
    {
        if (_engineGeneration == generation) return;
        _options = new RegistryOptions(themeName);
        _registry = new Registry(_options);
        _theme = _registry.GetTheme();
        _grammarCache.Clear();
        _engineGeneration = generation;
    }

    /// <summary>Caller holds _stateLock.</summary>
    private void Store(string key, List<SyntaxToken>[] tokens)
    {
        if (_tokenCache.Count >= TokenCacheLimit) _tokenCache.Clear();
        _tokenCache[key] = tokens;
    }

    /// <summary>Caller holds _stateLock.</summary>
    private void Enqueue(WorkItem item)
    {
        if (!_queuedKeys.Add(item.Key)) return;   // already on its way
        _queue.Enqueue(item);
        if (_workerRunning) return;
        _workerRunning = true;
        Task.Run(DrainQueue);
    }

    /// <summary>
    /// One worker at a time, so the first blocks of a document go through in order and the
    /// engine is only ever built once.
    /// </summary>
    private void DrainQueue()
    {
        bool produced = false;
        while (true)
        {
            WorkItem item;
            ThemeName themeName;
            lock (_stateLock)
            {
                if (_queue.Count == 0)
                {
                    _workerRunning = false;
                    break;
                }
                item = _queue.Dequeue();
                if (item.Generation != _generation) continue;   // a theme change overtook it
                themeName = _themeName;
            }

            List<SyntaxToken>[]? tokens = null;
            try
            {
                lock (_engineLock)
                {
                    EnsureEngine(item.Generation, themeName);
                    tokens = TokenizeCore(item.Language, item.Lines);
                }
            }
            catch (Exception)
            {
                // Leave the block uncoloured here. The language is still marked warm below, so the
                // next parse runs it synchronously and a fault surfaces there, as it always did.
            }

            lock (_stateLock)
            {
                if (item.Generation != _generation) continue;
                _queuedKeys.Remove(item.Key);
                _warmLanguages.Add(item.Language);
                if (tokens != null)
                {
                    Store(item.Key, tokens);
                    produced = true;
                }
            }
        }

        // Once per drain, not per block: a document opening with many code blocks gets one
        // re-parse when they are all done rather than one per block.
        if (produced)
            TokensReady?.Invoke();
    }

    /// <summary>
    /// Language, then every line, each terminated by a separator that cannot occur in source.
    /// </summary>
    private static string BuildCacheKey(string language, IReadOnlyList<string> lines)
    {
        var sb = new StringBuilder(language.Length + 1 + lines.Count * 40);
        sb.Append(language).Append('\u0000');
        for (int i = 0; i < lines.Count; i++)
            sb.Append(lines[i]).Append('\u0000');
        return sb.ToString();
    }

    private List<SyntaxToken>[]? TokenizeCore(string language, IReadOnlyList<string> lines)
    {
        var grammar = GetGrammar(language);
        if (grammar == null) return null;

        var result = new List<SyntaxToken>[lines.Count];
        IStateStack? ruleStack = null;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];

            if (line.Length > 0)
            {
                var lineResult = grammar.TokenizeLine(line, ruleStack, TimeSpan.FromMilliseconds(500));
                ruleStack = lineResult.RuleStack;

                var tokens = TokenizeResult(lineResult, line);

                if (tokens.Count == 0)
                {
                    var freshResult = grammar.TokenizeLine(line, null, TimeSpan.FromMilliseconds(500));
                    ruleStack = freshResult.RuleStack;
                    tokens = TokenizeResult(freshResult, line);
                }

                result[i] = tokens;
            }
            else
            {
                var lineResult = grammar.TokenizeLine(" ", ruleStack, TimeSpan.FromMilliseconds(500));
                ruleStack = lineResult.RuleStack;
                result[i] = new List<SyntaxToken>();
            }
        }

        return result;
    }

    private List<SyntaxToken> TokenizeResult(ITokenizeLineResult lineResult, string line)
    {
        var tokens = new List<SyntaxToken>();
        foreach (var token in lineResult.Tokens)
        {
            int start = token.StartIndex;
            int end = Math.Min(token.EndIndex, line.Length);
            if (end <= start) continue;

            int argb = ResolveColor(token.Scopes);
            if (argb != 0)
                tokens.Add(new SyntaxToken(start, end - start, argb));
        }
        return tokens;
    }

    private int ResolveColor(IList<string> scopes)
    {
        int fg = 0;
        foreach (var themeRule in _theme!.Match(scopes))
        {
            if (themeRule.foreground > 0)
            {
                fg = themeRule.foreground;
                break;
            }
        }

        if (fg == 0) return 0;

        string? hex = _theme!.GetColor(fg);
        if (hex == null) return 0;

        return ParseHexColor(hex);
    }

    private static int ParseHexColor(string hex)
    {
        var span = hex.AsSpan();
        if (span.Length > 0 && span[0] == '#')
            span = span[1..];

        if (span.Length == 6 && int.TryParse(span, System.Globalization.NumberStyles.HexNumber, null, out int rgb))
            return unchecked((int)0xFF000000) | rgb;

        if (span.Length == 8 && uint.TryParse(span, System.Globalization.NumberStyles.HexNumber, null, out uint argb))
            return unchecked((int)argb);

        return 0;
    }

    private IGrammar? GetGrammar(string language)
    {
        if (_grammarCache.TryGetValue(language, out var cached))
            return cached;

        string? ext = MapLanguageToExtension(language);
        IGrammar? grammar = null;

        if (ext != null)
        {
            try
            {
                string? scope = _options!.GetScopeByExtension(ext);
                if (scope != null)
                    grammar = _registry!.LoadGrammar(scope);
            }
            catch (Exception)
            {
                // Unknown extension — fall through to null
            }
        }

        if (grammar == null)
        {
            try
            {
                string? scope = _options!.GetScopeByLanguageId(language);
                if (scope != null)
                    grammar = _registry!.LoadGrammar(scope);
            }
            catch (Exception)
            {
                // Unknown language — fall through to null
            }
        }

        _grammarCache[language] = grammar;
        return grammar;
    }

    private static string? MapLanguageToExtension(string language)
    {
        return language.ToLowerInvariant() switch
        {
            "csharp" or "cs" or "c#" => ".cs",
            "javascript" or "js" => ".js",
            "typescript" or "ts" => ".ts",
            "python" or "py" => ".py",
            "json" or "jsonc" => ".json",
            "xml" => ".xml",
            "html" or "htm" => ".html",
            "css" => ".css",
            "yaml" or "yml" => ".yaml",
            "sql" => ".sql",
            "rust" or "rs" => ".rs",
            "go" or "golang" => ".go",
            "java" => ".java",
            "cpp" or "c++" => ".cpp",
            "c" => ".c",
            "bash" or "sh" or "shell" or "zsh" => ".sh",
            "powershell" or "ps1" or "pwsh" => ".ps1",
            "ruby" or "rb" => ".rb",
            "php" => ".php",
            "swift" => ".swift",
            "kotlin" or "kt" => ".kt",
            "markdown" or "md" => ".md",
            "toml" => ".toml",
            "lua" => ".lua",
            "r" => ".r",
            "scala" => ".scala",
            "fsharp" or "fs" or "f#" => ".fs",
            "dockerfile" => ".dockerfile",
            "makefile" => ".makefile",
            "perl" or "pl" => ".pl",
            "objective-c" or "objc" => ".m",
            "scss" => ".scss",
            "less" => ".less",
            _ => null,
        };
    }
}
