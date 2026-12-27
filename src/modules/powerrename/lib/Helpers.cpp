#include "pch.h"
#include "Helpers.h"
#include "MetadataTypes.h"
#include "Randomizer.h"
#include <ShlGuid.h>
#include <array>
#include <cstring>
#include <filesystem>
#include <unordered_map>
#include <unordered_set>
#include <algorithm>
#include <icu.h>

#pragma comment(lib, "icu.lib")

namespace fs = std::filesystem;

namespace
{
    const int MAX_INPUT_STRING_LEN = 1024;

    const wchar_t c_rootRegPath[] = L"Software\\Microsoft\\PowerRename";

    struct BraceMatch
    {
        size_t closePos = std::wstring::npos;
        bool hasNestedBrace = false;
    };

    // Builds an O(N) matching table for every '{' from baseOffset to EOF using an
    // explicit stack (O(1) call stack). Each closed '{' records its matching '}' and
    // whether it contained any inner '{'. Unclosed '{' entries keep closePos == npos.
    std::vector<BraceMatch> BuildBraceMatchTable(const std::wstring& input, size_t baseOffset)
    {
        std::vector<BraceMatch> table(input.size() - baseOffset);
        struct OpenBrace
        {
            size_t pos;
            bool hasNestedBrace;
        };
        std::vector<OpenBrace> stack;
        for (size_t k = baseOffset; k < input.size(); ++k)
        {
            if (input[k] == L'{')
            {
                if (!stack.empty())
                {
                    stack.back().hasNestedBrace = true;
                }
                stack.push_back({ k, false });
            }
            else if (input[k] == L'}' && !stack.empty())
            {
                const OpenBrace open = stack.back();
                stack.pop_back();
                table[open.pos - baseOffset] = { k, open.hasNestedBrace };
            }
        }
        return table;
    }

    struct StringViewHash
    {
        using is_transparent = void;

        size_t operator()(std::wstring_view value) const noexcept
        {
            return std::hash<std::wstring_view>{}(value);
        }
    };

    using TransparentPatternSet = std::unordered_set<std::wstring, StringViewHash, std::equal_to<>>;

    struct PatternTables
    {
        TransparentPatternSet datePatterns;
        TransparentPatternSet metadataPatterns;
        TransparentPatternSet exifPatterns;
        TransparentPatternSet xmpPatterns;
        size_t maxPatternLength = 0;
    };

    const PatternTables& GetPatternTables()
    {
        static const PatternTables tables = []() {
            PatternTables result;
            static constexpr std::array<PCWSTR, 24> dateNames = {
                L"YYYY", L"YY", L"Y",
                L"MMMM", L"MMM", L"MM", L"M",
                L"DDDD", L"DDD", L"DD", L"D",
                L"HH", L"H",
                L"TT", L"tt",
                L"hh", L"h",
                L"mm", L"m",
                L"ss", L"s",
                L"fff", L"ff", L"f",
            };
            result.datePatterns.reserve(dateNames.size());
            for (const auto name : dateNames)
            {
                const std::wstring pattern(name);
                result.maxPatternLength = std::max(result.maxPatternLength, pattern.length());
                result.datePatterns.insert(pattern);
            }

            const auto allMetadata = PowerRenameLib::MetadataPatternExtractor::GetAllPossiblePatterns();
            result.metadataPatterns.reserve(allMetadata.size());
            for (const auto& pattern : allMetadata)
            {
                result.maxPatternLength = std::max(result.maxPatternLength, pattern.length());
                result.metadataPatterns.insert(pattern);
            }

            const auto exif = PowerRenameLib::MetadataPatternExtractor::GetSupportedPatterns(PowerRenameLib::MetadataType::EXIF);
            result.exifPatterns.insert(exif.begin(), exif.end());

            const auto xmp = PowerRenameLib::MetadataPatternExtractor::GetSupportedPatterns(PowerRenameLib::MetadataType::XMP);
            result.xmpPatterns.insert(xmp.begin(), xmp.end());

            return result;
        }();

        return tables;
    }

    enum class UnicodeCase
    {
        Lower,
        Upper,
        Title,
    };

    HRESULT ChangeUnicodeCase(const std::u16string& text, UnicodeCase casing, std::u16string& mapped)
    {
        if (text.size() > INT32_MAX)
        {
            return E_INVALIDARG;
        }

        UErrorCode status = U_ZERO_ERROR;
        std::unique_ptr<UCaseMap, decltype(&ucasemap_close)> caseMap(nullptr, ucasemap_close);
        if (casing == UnicodeCase::Title)
        {
            // Titlecase only the start of this suffix, not every word. The caller has
            // already selected the first alphabetic character, so ICU must not skip it.
            caseMap.reset(ucasemap_open(nullptr, U_TITLECASE_WHOLE_STRING | U_TITLECASE_NO_BREAK_ADJUSTMENT, &status));
            if (U_FAILURE(status))
            {
                return E_FAIL;
            }
        }

        auto map = [&](UChar* destination, int32_t capacity) {
            if (casing == UnicodeCase::Title)
            {
                return ucasemap_toTitle(caseMap.get(), destination, capacity, text.data(), static_cast<int32_t>(text.size()), &status);
            }

            auto operation = casing == UnicodeCase::Upper ? u_strToUpper : u_strToLower;
            return operation(destination, capacity, text.data(), static_cast<int32_t>(text.size()), nullptr, &status);
        };

        // Unicode mappings can expand the text (for example, sharp s becomes "Ss").
        // Preflight the required UTF-16 length; buffer overflow is expected here.
        int32_t length = map(nullptr, 0);

        if (status != U_BUFFER_OVERFLOW_ERROR && U_FAILURE(status))
        {
            return E_FAIL;
        }

        if (length == INT32_MAX)
        {
            return E_INVALIDARG;
        }

        // Reserve the terminator too, then clear the preflight error before mapping.
        mapped.resize(static_cast<size_t>(length) + 1);
        status = U_ZERO_ERROR;
        length = map(mapped.data(), static_cast<int32_t>(mapped.size()));

        if (U_FAILURE(status))
        {
            return E_FAIL;
        }

        mapped.resize(length);

        return S_OK;
    }

    // Helper function: Find the longest matching pattern starting at the given position.
    // Returns a view into input, or an empty view if no match found (zero allocations).
    std::wstring_view FindLongestPattern(
        const std::wstring& input,
        size_t startPos,
        size_t maxPatternLength,
        const TransparentPatternSet& validPatterns)
    {
        const size_t remaining = input.length() - startPos;
        const size_t searchLength = std::min(maxPatternLength, remaining);
        const std::wstring_view inputView(input);

        // Try to match from longest to shortest to ensure greedy matching
        // e.g., DATE_TAKEN_YYYY should be matched before DATE_TAKEN_YY
        for (size_t len = searchLength; len > 0; --len)
        {
            const std::wstring_view candidate = inputView.substr(startPos, len);
            if (validPatterns.find(candidate) != validPatterns.end())
            {
                return candidate;
            }
        }

        return {};
    }

    // Helper function: Get the replacement value for a pattern
    // Returns the actual metadata value if available; if not, returns the pattern name with $ prefix
    std::wstring GetPatternValue(
        const std::wstring& patternName,
        const PowerRenameLib::MetadataPatternMap& patterns)
    {
        auto it = patterns.find(patternName);

        // Return actual value if found and valid (non-empty)
        if (it != patterns.end() && !it->second.empty())
        {
            return it->second;
        }

        // Return pattern name with $ prefix if value is unavailable
        // This provides visual feedback that the field exists but has no data
        return L"$" + patternName;
    }
}

HRESULT GetTrimmedFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source)
{
    HRESULT hr = E_INVALIDARG;
    if (source)
    {
        PWSTR newName = nullptr;
        hr = SHStrDup(source, &newName);
        if (SUCCEEDED(hr))
        {
            size_t firstValidIndex = 0, lastValidIndex = wcslen(newName) - 1;
            while (firstValidIndex <= lastValidIndex && iswspace(newName[firstValidIndex]))
            {
                firstValidIndex++;
            }
            while (firstValidIndex <= lastValidIndex && (iswspace(newName[lastValidIndex]) || newName[lastValidIndex] == L'.'))
            {
                lastValidIndex--;
            }
            newName[lastValidIndex + 1] = '\0';

            hr = StringCchCopy(result, cchMax, newName + firstValidIndex);
        }
        CoTaskMemFree(newName);
    }

    return hr;
}

HRESULT GetTransformedFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source, DWORD flags, bool isFolder)
{
    std::locale::global(std::locale(""));
    HRESULT hr = E_INVALIDARG;

    auto contractionOrSingleQuotedWordCheck = [](std::wstring stem, size_t i) {
        return !i || stem[i - 1] != '\'' || (i == 1 || iswpunct(stem[i - 2]) || iswspace(stem[i - 2]));
    };

    if (source && flags)
    {
        if (flags & Uppercase)
        {
            if (isFolder)
            {
                hr = StringCchCopy(result, cchMax, source);
                if (SUCCEEDED(hr))
                {
                    std::transform(result, result + wcslen(result), result, ::towupper);
                }
            }
            else
            {
                if (flags & NameOnly)
                {
                    std::wstring stem = fs::path(source).stem().wstring();
                    std::transform(stem.begin(), stem.end(), stem.begin(), ::towupper);
                    hr = StringCchPrintf(result, cchMax, L"%s%s", stem.c_str(), fs::path(source).extension().c_str());
                }
                else if (flags & ExtensionOnly)
                {
                    std::wstring extension = fs::path(source).extension().wstring();
                    if (!extension.empty())
                    {
                        std::transform(extension.begin(), extension.end(), extension.begin(), ::towupper);
                        hr = StringCchPrintf(result, cchMax, L"%s%s", fs::path(source).stem().c_str(), extension.c_str());
                    }
                    else
                    {
                        hr = StringCchCopy(result, cchMax, source);
                        if (SUCCEEDED(hr))
                        {
                            std::transform(result, result + wcslen(result), result, ::towupper);
                        }
                    }
                }
                else
                {
                    hr = StringCchCopy(result, cchMax, source);
                    if (SUCCEEDED(hr))
                    {
                        std::transform(result, result + wcslen(result), result, ::towupper);
                    }
                }
            }
        }
        else if (flags & Lowercase)
        {
            if (isFolder)
            {
                hr = StringCchCopy(result, cchMax, source);
                if (SUCCEEDED(hr))
                {
                    std::transform(result, result + wcslen(result), result, ::towlower);
                }
            }
            else
            {
                if (flags & NameOnly)
                {
                    std::wstring stem = fs::path(source).stem().wstring();
                    std::transform(stem.begin(), stem.end(), stem.begin(), ::towlower);
                    hr = StringCchPrintf(result, cchMax, L"%s%s", stem.c_str(), fs::path(source).extension().c_str());
                }
                else if (flags & ExtensionOnly)
                {
                    std::wstring extension = fs::path(source).extension().wstring();
                    if (!extension.empty())
                    {
                        std::transform(extension.begin(), extension.end(), extension.begin(), ::towlower);
                        hr = StringCchPrintf(result, cchMax, L"%s%s", fs::path(source).stem().c_str(), extension.c_str());
                    }
                    else
                    {
                        hr = StringCchCopy(result, cchMax, source);
                        if (SUCCEEDED(hr))
                        {
                            std::transform(result, result + wcslen(result), result, ::towlower);
                        }
                    }
                }
                else
                {
                    hr = StringCchCopy(result, cchMax, source);
                    if (SUCCEEDED(hr))
                    {
                        std::transform(result, result + wcslen(result), result, ::towlower);
                    }
                }
            }
        }
        else if (flags & TitleCase)
        {
            if (!(flags & ExtensionOnly))
            {
                std::vector<std::wstring> exceptions = { L"a", L"an", L"to", L"the", L"at", L"by", L"for", L"in", L"of", L"on", L"up", L"and", L"as", L"but", L"or", L"nor" };
                std::wstring stem = isFolder ? source : fs::path(source).stem().wstring();
                std::wstring extension = isFolder ? L"" : fs::path(source).extension().wstring();

                size_t stemLength = stem.length();
                bool isFirstWord = true;

                while (stemLength > 0 && (iswspace(stem[stemLength - 1]) || iswpunct(stem[stemLength - 1])))
                {
                    stemLength--;
                }

                for (size_t i = 0; i < stemLength; i++)
                {
                    if (!i || iswspace(stem[i - 1]) || (iswpunct(stem[i - 1]) && contractionOrSingleQuotedWordCheck(stem, i)))
                    {
                        if (iswspace(stem[i]) || iswpunct(stem[i]))
                        {
                            continue;
                        }
                        size_t wordLength = 0;
                        while (i + wordLength < stemLength && !iswspace(stem[i + wordLength]) && !iswpunct(stem[i + wordLength]))
                        {
                            wordLength++;
                        }

                        auto subStr = stem.substr(i, wordLength);
                        std::transform(subStr.begin(), subStr.end(), subStr.begin(), ::towlower);
                        if (isFirstWord || i + wordLength == stemLength || std::find(exceptions.begin(), exceptions.end(), subStr) == exceptions.end())
                        {
                            stem[i] = towupper(stem[i]);
                            isFirstWord = false;
                        }
                        else
                        {
                            stem[i] = towlower(stem[i]);
                        }
                    }
                    else
                    {
                        stem[i] = towlower(stem[i]);
                    }
                }
                hr = StringCchPrintf(result, cchMax, L"%s%s", stem.c_str(), extension.c_str());
            }
            else
            {
                hr = StringCchCopy(result, cchMax, source);
            }
        }
        else if (flags & Capitalized)
        {
            if (!(flags & ExtensionOnly))
            {
                std::wstring stem = isFolder ? source : fs::path(source).stem().wstring();
                std::wstring extension = isFolder ? L"" : fs::path(source).extension().wstring();

                size_t stemLength = stem.length();

                while (stemLength > 0 && (iswspace(stem[stemLength - 1]) || iswpunct(stem[stemLength - 1])))
                {
                    stemLength--;
                }

                for (size_t i = 0; i < stemLength; i++)
                {
                    if (!i || iswspace(stem[i - 1]) || (iswpunct(stem[i - 1]) && contractionOrSingleQuotedWordCheck(stem, i)))
                    {
                        if (iswspace(stem[i]) || iswpunct(stem[i]))
                        {
                            continue;
                        }
                        else
                        {
                            stem[i] = towupper(stem[i]);
                        }
                    }
                    else
                    {
                        stem[i] = towlower(stem[i]);
                    }
                }
                hr = StringCchPrintf(result, cchMax, L"%s%s", stem.c_str(), extension.c_str());
            }
            else
            {
                hr = StringCchCopy(result, cchMax, source);
            }
        }
        else if (flags & SentenceCase)
        {
            if (!(flags & ExtensionOnly))
            {
                std::wstring stem = isFolder ? source : fs::path(source).stem().wstring();
                std::wstring extension = isFolder ? L"" : fs::path(source).extension().wstring();

                std::u16string originalStem(stem.begin(), stem.end());
                if (originalStem.size() > INT32_MAX)
                {
                    return E_INVALIDARG;
                }

                // Normalize the stem to NFC before casing so canonically equivalent
                // spellings receive the same locale-sensitive mapping. For example,
                // e + combining acute becomes U+00E9. Leave the extension unchanged.
                UErrorCode status = U_ZERO_ERROR;

                // ICU's normalizer preserves unmatched surrogates allowed in filenames.
                const UNormalizer2* normalizer = unorm2_getNFCInstance(&status);
                if (U_FAILURE(status))
                {
                    return E_FAIL;
                }

                int32_t length = unorm2_normalize(
                    normalizer,
                    originalStem.data(),
                    static_cast<int32_t>(originalStem.size()),
                    nullptr,
                    0,
                    &status);
                if (status != U_BUFFER_OVERFLOW_ERROR && U_FAILURE(status))
                {
                    return E_FAIL;
                }

                // The destination capacity must also fit one code unit for a terminator.
                if (length == INT32_MAX)
                {
                    return E_INVALIDARG;
                }

                std::u16string normalized(static_cast<size_t>(length) + 1, u'\0');

                status = U_ZERO_ERROR;
                length = unorm2_normalize(
                    normalizer,
                    originalStem.data(),
                    static_cast<int32_t>(originalStem.size()),
                    normalized.data(),
                    static_cast<int32_t>(normalized.size()),
                    &status);
                if (U_FAILURE(status))
                {
                    return E_FAIL;
                }

                // ICU returns the text length without the terminator.
                normalized.resize(length);
                originalStem = std::move(normalized);

                // Inspect complete code points so a supplementary-plane letter counts
                // as the first letter rather than letting a later Latin letter win.
                size_t firstAlphabetic = originalStem.size();
                for (int32_t i = 0; i < static_cast<int32_t>(originalStem.size());)
                {
                    int32_t start = i;
                    UChar32 character;
                    U16_NEXT(originalStem.data(), i, static_cast<int32_t>(originalStem.size()), character);

                    if (u_isalpha(character))
                    {
                        firstAlphabetic = static_cast<size_t>(start);
                        break;
                    }
                }

                // Non-alphabetic characters can still have case mappings. Lowercase
                // the prefix separately; if no letter was found, it is the entire stem.
                std::u16string mappedStem;
                hr = ChangeUnicodeCase(originalStem.substr(0, firstAlphabetic), UnicodeCase::Lower, mappedStem);
                if (FAILED(hr))
                {
                    return hr;
                }

                if (firstAlphabetic != originalStem.size())
                {
                    // Map the original suffix in one operation so the first letter's
                    // combining marks and the remaining letters retain their casing
                    // context.
                    std::u16string titlecased;
                    hr = ChangeUnicodeCase(originalStem.substr(firstAlphabetic), UnicodeCase::Title, titlecased);
                    if (FAILED(hr))
                    {
                        return hr;
                    }

                    mappedStem += titlecased;
                }

                stem.assign(mappedStem.begin(), mappedStem.end());
                hr = StringCchPrintf(result, cchMax, L"%s%s", stem.c_str(), extension.c_str());
            }
            else
            {
                hr = StringCchCopy(result, cchMax, source);
            }
        }
        else
        {
            hr = StringCchCopy(result, cchMax, source);
        }
    }

    return hr;
}

namespace PowerRenameLib
{
    // Tokenizes a raw replacement expression in one O(N) left-to-right pass without
    // regexes. All syntax delimiters ('$', '{', '}', ASCII digits, and token names) are
    // pure ASCII (< 0x80), so literal slices never split UTF-16 surrogate pairs or detach
    // combining marks. Tokens are matched greedily from the original text and never
    // reinterpreted after expansion.
    std::vector<ReplacementToken> ParseReplacementTokens(const std::wstring& input, DWORD flags)
    {
        const bool enumerate = (flags & EnumerateItems) != 0;
        const bool randomize = (flags & RandomizeItems) != 0;
        const bool useRegex = (flags & UseRegularExpressions) != 0;
        const auto& tables = GetPatternTables();

        std::vector<ReplacementToken> tokens;
        auto appendLiteral = [&tokens](std::wstring_view text) {
            if (text.empty())
            {
                return;
            }

            if (!tokens.empty() && tokens.back().kind == ReplacementTokenKind::Literal)
            {
                tokens.back().raw.append(text);
                tokens.back().value.append(text);
            }
            else
            {
                tokens.push_back({ ReplacementTokenKind::Literal, std::wstring(text), std::wstring(text) });
            }
        };

        auto appendLiteralDollars = [&appendLiteral](size_t count) {
            if (count > 0)
            {
                appendLiteral(std::wstring(count, L'$'));
            }
        };

        std::vector<BraceMatch> braceMatches;
        size_t braceBase = 0;

        size_t i = 0;
        while (i < input.size())
        {
            if (input[i] != L'$')
            {
                const size_t literalEnd = input.find(L'$', i);
                const size_t end = (literalEnd == std::wstring::npos) ? input.size() : literalEnd;
                appendLiteral(std::wstring_view(input).substr(i, end - i));
                i = end;
                continue;
            }

            size_t next = i;
            while (next < input.size() && input[next] == L'$')
            {
                ++next;
            }
            const size_t dollarCount = next - i;

            // Universal escaping rule for every token type: each "$$" pair emits a literal
            // '$', and only an odd run leaves one unescaped '$' at lastDollar to start a token.
            appendLiteralDollars(dollarCount / 2);
            if ((dollarCount % 2 == 0) || next >= input.size())
            {
                if (dollarCount % 2 == 1)
                {
                    appendLiteral(L"$");
                }
                i = next;
                continue;
            }

            const size_t lastDollar = next - 1;
            if (input[next] == L'{')
            {
                if (enumerate || randomize)
                {
                    if (braceMatches.empty())
                    {
                        braceBase = next;
                        braceMatches = BuildBraceMatchTable(input, braceBase);
                    }
                    const BraceMatch match = braceMatches[next - braceBase];
                    if (match.closePos == std::wstring::npos)
                    {
                        // Unclosed "${" stays literal so inner/trailing valid tokens still expand.
                        appendLiteral(L"${");
                        i = next + 1;
                        continue;
                    }
                    if (match.hasNestedBrace)
                    {
                        // Only closed nested ${...{...}...} spans stay completely literal.
                        appendLiteral(std::wstring_view(input).substr(lastDollar, (match.closePos + 1) - lastDollar));
                        i = match.closePos + 1;
                        continue;
                    }
                    const std::wstring_view inner(input.data() + next + 1, match.closePos - (next + 1));
                    // When RandomizeItems is set without EnumerateItems, only consume
                    // valid randomizer spans, so "${$YYYY}" and Boost "${1}" behave normally.
                    const bool accepted = enumerate || (randomize && ParseRandomizerContent(inner).isValid());
                    if (accepted)
                    {
                        tokens.push_back({
                            ReplacementTokenKind::BraceToken,
                            input.substr(lastDollar, (match.closePos + 1) - lastDollar),
                            std::wstring(inner),
                        });
                        i = match.closePos + 1;
                        continue;
                    }
                }

                if (useRegex)
                {
                    // Scan digits directly so repeated unclosed "${" sequences stay O(N)
                    // when brace tokens are disabled.
                    size_t endDigits = next + 1;
                    while (endDigits < input.size() && input[endDigits] >= L'0' && input[endDigits] <= L'9')
                    {
                        ++endDigits;
                    }

                    if (endDigits > next + 1 && endDigits < input.size() && input[endDigits] == L'}')
                    {
                        const std::wstring_view digits(input.data() + next + 1, endDigits - (next + 1));
                        const bool isZeroGroup = std::all_of(digits.begin(), digits.end(), [](wchar_t ch) { return ch == L'0'; });
                        if (!isZeroGroup)
                        {
                            const std::wstring raw = input.substr(lastDollar, (endDigits + 1) - lastDollar);
                            tokens.push_back({ ReplacementTokenKind::RegexCapture, raw, raw });
                            i = endDigits + 1;
                            continue;
                        }
                    }
                }

                appendLiteral(L"$");
                i = next;
                continue;
            }

            // Greedy longest match across date and metadata names to prevent prefix
            // collisions such as $DATE_TAKEN_YYYY vs $D and $HEIGHT vs $H.
            const std::wstring_view metadataMatch = FindLongestPattern(input, next, tables.maxPatternLength, tables.metadataPatterns);
            const std::wstring_view dateMatch = FindLongestPattern(input, next, tables.maxPatternLength, tables.datePatterns);
            if (!metadataMatch.empty() && metadataMatch.length() >= dateMatch.length())
            {
                tokens.push_back({
                    ReplacementTokenKind::Metadata,
                    input.substr(next - 1, 1 + metadataMatch.length()),
                    std::wstring(metadataMatch),
                });
                i = next + metadataMatch.length();
                continue;
            }

            if (!dateMatch.empty())
            {
                tokens.push_back({
                    ReplacementTokenKind::Date,
                    input.substr(next - 1, 1 + dateMatch.length()),
                    std::wstring(dateMatch),
                });
                i = next + dateMatch.length();
                continue;
            }

            if (useRegex)
            {
                const wchar_t ch = input[next];
                if (ch == L'0')
                {
                    // Existing contract: $0 is literal "$0", not the whole-match capture.
                    appendLiteral(L"$0");
                    i = next + 1;
                    continue;
                }

                if (ch >= L'1' && ch <= L'9')
                {
                    size_t endDigits = next + 1;
                    while (endDigits < input.size() && input[endDigits] >= L'0' && input[endDigits] <= L'9')
                    {
                        ++endDigits;
                    }
                    const std::wstring digits = input.substr(next, endDigits - next);
                    // Prefix with "0" ($n -> $0n) to preserve PR #5116's established contract:
                    // - std::wregex reads strictly 2 digits ($01 + remaining digits), so $1-$9
                    //   work safely before trailing digits and $123 stays group 1 + "23".
                    // - boost::wregex reads all consecutive digits ($012 == group 12), so
                    //   multi-digit groups continue to work when the search regex has 10+ groups.
                    tokens.push_back({
                        ReplacementTokenKind::RegexCapture,
                        input.substr(next - 1, 1 + digits.length()),
                        L"$0" + digits,
                    });
                    i = endDigits;
                    continue;
                }

                if (ch == L'&' || ch == L'`' || ch == L'\'')
                {
                    const std::wstring raw = input.substr(next - 1, 2);
                    tokens.push_back({ ReplacementTokenKind::RegexCapture, raw, raw });
                    i = next + 1;
                    continue;
                }

                if (ch == L'+' && (next + 1) < input.size() && input[next + 1] == L'{')
                {
                    // Boost named capture group syntax: $+{groupname} (see #52559).
                    // Does not collide with ${...} enumeration/randomizer tokens.
                    // Stop on '{' as well as '}' so repeated unclosed "$+{" sequences stay O(N).
                    // Leave empty "$+{}" and unclosed/nested "$+{" literal so following tokens still expand.
                    const size_t nameStart = next + 2;
                    size_t closeBrace = nameStart;
                    while (closeBrace < input.size() && input[closeBrace] != L'}' && input[closeBrace] != L'{')
                    {
                        ++closeBrace;
                    }

                    if (closeBrace > nameStart && closeBrace < input.size() && input[closeBrace] == L'}')
                    {
                        const std::wstring raw = input.substr(next - 1, (closeBrace + 1) - (next - 1));
                        tokens.push_back({ ReplacementTokenKind::RegexCapture, raw, raw });
                        i = closeBrace + 1;
                        continue;
                    }

                    appendLiteral(L"$+{");
                    i = nameStart;
                    continue;
                }
            }

            appendLiteral(L"$");
            i = next;
        }

        return tokens;
    }

    std::wstring FormatDateToken(std::wstring_view token, const SYSTEMTIME& fileTime, _In_ PCWSTR localeName)
    {
        wchar_t buffer[MAX_PATH] = {};
        int hour12 = fileTime.wHour % 12;
        if (hour12 == 0)
        {
            hour12 = 12;
        }

        if (token == L"YYYY")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%04d", fileTime.wYear);
        }
        else if (token == L"YY")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", fileTime.wYear % 100);
        }
        else if (token == L"Y")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", fileTime.wYear % 10);
        }
        else if (token == L"MMMM" || token == L"MMM" || token == L"DDDD" || token == L"DDD")
        {
            PCWSTR format = (token == L"DDDD") ? L"dddd" : (token == L"DDD") ? L"ddd" : (token == L"MMMM") ? L"MMMM" : L"MMM";
            PCWSTR effectiveLocale = (localeName && *localeName) ? localeName : LOCALE_NAME_USER_DEFAULT;
            const int len = GetDateFormatEx(effectiveLocale, NULL, &fileTime, format, buffer, ARRAYSIZE(buffer), NULL);
            if (len > 1 && buffer[0] != L'\0')
            {
                const int firstLen = (len > 2 && IS_SURROGATE_PAIR(buffer[0], buffer[1])) ? 2 : 1;
                wchar_t upper[4]{};
                // LCMapStringEx requires distinct source and destination buffers.
                const int mapped = LCMapStringEx(
                    effectiveLocale,
                    LCMAP_UPPERCASE | LCMAP_LINGUISTIC_CASING,
                    buffer,
                    firstLen,
                    upper,
                    ARRAYSIZE(upper),
                    nullptr,
                    nullptr,
                    0);
                if (mapped > 0)
                {
                    std::wstring result(upper, static_cast<size_t>(mapped));
                    result.append(buffer + firstLen);
                    return result;
                }
            }
        }
        else if (token == L"MM")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", fileTime.wMonth);
        }
        else if (token == L"M")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", fileTime.wMonth);
        }
        else if (token == L"DD")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", fileTime.wDay);
        }
        else if (token == L"D")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", fileTime.wDay);
        }
        else if (token == L"HH")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", hour12);
        }
        else if (token == L"H")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", hour12);
        }
        else if (token == L"TT")
        {
            return (fileTime.wHour < 12) ? L"AM" : L"PM";
        }
        else if (token == L"tt")
        {
            return (fileTime.wHour < 12) ? L"am" : L"pm";
        }
        else if (token == L"hh")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", fileTime.wHour);
        }
        else if (token == L"h")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", fileTime.wHour);
        }
        else if (token == L"mm")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", fileTime.wMinute);
        }
        else if (token == L"m")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", fileTime.wMinute);
        }
        else if (token == L"ss")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", fileTime.wSecond);
        }
        else if (token == L"s")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", fileTime.wSecond);
        }
        else if (token == L"fff")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%03d", fileTime.wMilliseconds);
        }
        else if (token == L"ff")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%02d", fileTime.wMilliseconds / 10);
        }
        else if (token == L"f")
        {
            StringCchPrintf(buffer, ARRAYSIZE(buffer), L"%d", fileTime.wMilliseconds / 100);
        }
        else
        {
            return L"$" + std::wstring(token);
        }

        return buffer;
    }
}

bool isFileTimeUsed(_In_ PCWSTR source, DWORD flags)
{
    if (!source || !*source)
    {
        return false;
    }

    const auto tokens = PowerRenameLib::ParseReplacementTokens(source, flags);
    return std::any_of(tokens.begin(), tokens.end(), [](const PowerRenameLib::ReplacementToken& token) {
        return token.kind == PowerRenameLib::ReplacementTokenKind::Date;
    });
}

bool isMetadataUsed(_In_ PCWSTR source, PowerRenameLib::MetadataType metadataType, _In_opt_ PCWSTR filePath, bool isFolder, DWORD flags)
{
    if (!source) return false;

    // Early exit: If file path is provided, check file type first (fastest checks)
    // This avoids expensive pattern matching for files that don't support metadata
    if (filePath != nullptr)
    {
        // Folders don't support metadata extraction
        if (isFolder)
        {
            return false;
        }

        // Check if file path is valid
        if (wcslen(filePath) == 0)
        {
            return false;
        }

        // Get file extension
        std::wstring extension = fs::path(filePath).extension().wstring();

        // Convert to lowercase for case-insensitive comparison
        std::transform(extension.begin(), extension.end(), extension.begin(), ::towlower);

        // According to the metadata support table, only these formats support metadata extraction:
        // - JPEG (IFD, Exif, XMP, GPS, IPTC) - supports fast metadata encoding
        // - TIFF (IFD, Exif, XMP, GPS, IPTC) - supports fast metadata encoding
        // - PNG (text chunks)
        // - HEIF/HEIC (IFD, Exif, XMP, GPS) - requires HEIF Image Extensions from Microsoft Store
        // - AVIF (IFD, Exif, XMP, GPS) - requires AV1 Video Extension from Microsoft Store
        static const std::unordered_set<std::wstring> supportedExtensions = {
            L".jpg",
            L".jpeg",
            L".png",
            L".tif",
            L".tiff",
            L".heic",
            L".heif",
            L".avif"
        };

        // If file type doesn't support metadata, no need to check patterns
        if (supportedExtensions.find(extension) == supportedExtensions.end())
        {
            return false;
        }
    }

    const auto& tables = GetPatternTables();
    const TransparentPatternSet* supportedSet = nullptr;
    if (metadataType == PowerRenameLib::MetadataType::EXIF)
    {
        supportedSet = &tables.exifPatterns;
    }
    else if (metadataType == PowerRenameLib::MetadataType::XMP)
    {
        supportedSet = &tables.xmpPatterns;
    }
    else
    {
        return false;
    }

    const auto tokens = PowerRenameLib::ParseReplacementTokens(source, flags);
    return std::any_of(tokens.begin(), tokens.end(), [supportedSet](const PowerRenameLib::ReplacementToken& token) {
        return token.kind == PowerRenameLib::ReplacementTokenKind::Metadata &&
               supportedSet->find(token.value) != supportedSet->end();
    });
}

// Standalone date expansion helper sharing GetPatternTables()/FormatDateToken() with
// ParseReplacementTokens(). Unlike ParseReplacementTokens(), runs of '$' are preserved
// verbatim so callers that chain metadata or regex formatting still see escaped dollars.
HRESULT GetDatedFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source, SYSTEMTIME fileTime)
{
    if (!source || wcslen(source) == 0)
    {
        return E_INVALIDARG;
    }

    const auto& tables = GetPatternTables();
    const std::wstring input(source);
    std::wstring output;
    output.reserve(input.length() * 2);

    size_t pos = 0;
    while (pos < input.size())
    {
        if (input[pos] != L'$')
        {
            const size_t literalEnd = input.find(L'$', pos);
            const size_t end = (literalEnd == std::wstring::npos) ? input.size() : literalEnd;
            output.append(input, pos, end - pos);
            pos = end;
            continue;
        }

        size_t next = pos;
        while (next < input.size() && input[next] == L'$')
        {
            ++next;
        }
        const size_t dollarCount = next - pos;

        // Preserve runs of '$' verbatim in GetDatedFileName. Only odd runs before a non-
        // metadata date token expand the final '$' token.
        if ((dollarCount % 2 == 0) || next >= input.size())
        {
            output.append(dollarCount, L'$');
            pos = next;
            continue;
        }

        const std::wstring_view metadataMatch = FindLongestPattern(input, next, tables.maxPatternLength, tables.metadataPatterns);
        const std::wstring_view dateMatch = FindLongestPattern(input, next, tables.maxPatternLength, tables.datePatterns);
        if (!metadataMatch.empty() && metadataMatch.length() >= dateMatch.length())
        {
            output.append(dollarCount, L'$');
            output.append(metadataMatch);
            pos = next + metadataMatch.length();
        }
        else if (!dateMatch.empty())
        {
            output.append(dollarCount - 1, L'$');
            output.append(PowerRenameLib::FormatDateToken(dateMatch, fileTime, LOCALE_NAME_USER_DEFAULT));
            pos = next + dateMatch.length();
        }
        else
        {
            output.append(dollarCount, L'$');
            pos = next;
        }
    }

    return StringCchCopy(result, cchMax, output.c_str());
}

HRESULT GetMetadataFileName(_Out_ PWSTR result, UINT cchMax, _In_ PCWSTR source, const PowerRenameLib::MetadataPatternMap& patterns)
{
    if (!source || wcslen(source) == 0)
    {
        return E_INVALIDARG;
    }

    const auto& tables = GetPatternTables();
    const std::wstring input(source);
    std::wstring output;
    output.reserve(input.length() * 2);

    size_t pos = 0;
    while (pos < input.length())
    {
        // Handle regular characters
        if (input[pos] != L'$')
        {
            const size_t literalEnd = input.find(L'$', pos);
            const size_t end = (literalEnd == std::wstring::npos) ? input.length() : literalEnd;
            output.append(input, pos, end - pos);
            pos = end;
            continue;
        }

        // Count consecutive dollar signs
        size_t dollarCount = 0;
        while (pos < input.length() && input[pos] == L'$')
        {
            dollarCount++;
            pos++;
        }

        // Even number of dollars: all are escaped (e.g., $$ -> $, $$$$ -> $$)
        if (dollarCount % 2 == 0)
        {
            output.append(dollarCount / 2, L'$');
            continue;
        }

        // Odd number of dollars: pairs are escaped, last one might be a pattern prefix
        // e.g., $ -> might be pattern, $$$ -> $ + might be pattern
        const size_t escapedDollars = dollarCount / 2;

        // If no more characters, output all dollar signs
        if (pos >= input.length())
        {
            output.append(dollarCount, L'$');
            continue;
        }

        // Try to match a pattern (greedy matching for longest pattern)
        const std::wstring_view matchedPattern = FindLongestPattern(input, pos, tables.maxPatternLength, tables.metadataPatterns);

        if (matchedPattern.empty())
        {
            // No pattern matched, output all dollar signs
            output.append(dollarCount, L'$');
        }
        else
        {
            // Pattern matched. Output escaped dollars and the pattern value.
            output.append(escapedDollars, L'$');
            output += GetPatternValue(std::wstring(matchedPattern), patterns);

            pos += matchedPattern.length();
        }
    }

    return StringCchCopy(result, cchMax, output.c_str());
}


HRESULT GetShellItemArrayFromDataObject(_In_ IUnknown* dataSource, _COM_Outptr_ IShellItemArray** items)
{
    *items = nullptr;
    CComPtr<IDataObject> dataObj;
    HRESULT hr;
    if (SUCCEEDED(dataSource->QueryInterface(IID_PPV_ARGS(&dataObj))))
    {
        hr = SHCreateShellItemArrayFromDataObject(dataObj, IID_PPV_ARGS(items));
    }
    else
    {
        hr = dataSource->QueryInterface(IID_PPV_ARGS(items));
    }

    return hr;
}

BOOL GetEnumeratedFileName(__out_ecount(cchMax) PWSTR pszUniqueName, UINT cchMax, __in PCWSTR pszTemplate, __in_opt PCWSTR pszDir, unsigned long ulMinLong, __inout unsigned long* pulNumUsed)
{
    PWSTR pszName = nullptr;
    HRESULT hr = S_OK;
    BOOL fRet = FALSE;
    int cchDir = 0;

    if (0 != cchMax && pszUniqueName)
    {
        *pszUniqueName = 0;
        if (pszDir)
        {
            hr = StringCchCopy(pszUniqueName, cchMax, pszDir);
            if (SUCCEEDED(hr))
            {
                hr = PathCchAddBackslashEx(pszUniqueName, cchMax, &pszName, nullptr);
                if (SUCCEEDED(hr))
                {
                    cchDir = lstrlen(pszDir);
                }
            }
        }
        else
        {
            cchDir = 0;
            pszName = pszUniqueName;
        }
    }
    else
    {
        hr = E_INVALIDARG;
    }

    int cchTmp = 0;
    int cchStem = 0;
    PCWSTR pszStem = nullptr;
    PCWSTR pszRest = nullptr;
    wchar_t szFormat[MAX_PATH] = { 0 };

    if (SUCCEEDED(hr))
    {
        pszStem = pszTemplate;

        pszRest = StrChr(pszTemplate, L'(');
        while (pszRest)
        {
            PCWSTR pszEndUniq = CharNext(pszRest);
            while (*pszEndUniq && *pszEndUniq >= L'0' && *pszEndUniq <= L'9')
            {
                pszEndUniq++;
            }

            if (*pszEndUniq == L')' && (*CharNext(pszEndUniq) == L'\0' || CharNext(pszEndUniq) == PathFindExtension(pszTemplate)))
            {
                break;
            }

            pszRest = StrChr(CharNext(pszRest), L'(');
        }

        if (!pszRest)
        {
            pszRest = PathFindExtension(pszTemplate);
            cchStem = static_cast<int>(pszRest - pszTemplate);

            hr = StringCchCopy(szFormat, ARRAYSIZE(szFormat), L" (%lu)");
        }
        else
        {
            pszRest++;

            cchStem = static_cast<int>(pszRest - pszTemplate);

            while (*pszRest && *pszRest >= L'0' && *pszRest <= L'9')
            {
                pszRest++;
            }

            hr = StringCchCopy(szFormat, ARRAYSIZE(szFormat), L"%lu");
        }
    }

    unsigned long ulMax = 0;
    unsigned long ulMin = 0;
    if (SUCCEEDED(hr))
    {
        int cchFormat = lstrlen(szFormat);
        if (cchFormat < 3)
        {
            *pszUniqueName = L'\0';
            return FALSE;
        }
        ulMin = ulMinLong;
        cchTmp = cchMax - cchDir - cchStem - (cchFormat - 3);
        switch (cchTmp)
        {
        case 1:
            ulMax = 10;
            break;
        case 2:
            ulMax = 100;
            break;
        case 3:
            ulMax = 1000;
            break;
        case 4:
            ulMax = 10000;
            break;
        case 5:
            ulMax = 100000;
            break;
        default:
            if (cchTmp <= 0)
            {
                ulMax = ulMin;
            }
            else
            {
                ulMax = 1000000;
            }
            break;
        }
    }

    if (SUCCEEDED(hr))
    {
        hr = StringCchCopyN(pszName, pszUniqueName + cchMax - pszName, pszStem, cchStem);
        if (SUCCEEDED(hr))
        {
            PWSTR pszDigit = pszName + cchStem;

            for (unsigned long ul = ulMin; ((ul < ulMax) && (!fRet)); ul++)
            {
                wchar_t szTemp[MAX_PATH] = { 0 };
                hr = StringCchPrintf(szTemp, ARRAYSIZE(szTemp), szFormat, ul);
                if (SUCCEEDED(hr))
                {
                    hr = StringCchCat(szTemp, ARRAYSIZE(szTemp), pszRest);
                    if (SUCCEEDED(hr))
                    {
                        hr = StringCchCopy(pszDigit, pszUniqueName + cchMax - pszDigit, szTemp);
                        if (SUCCEEDED(hr))
                        {
                            if (!PathFileExists(pszUniqueName))
                            {
                                (*pulNumUsed) = ul;
                                fRet = TRUE;
                            }
                        }
                    }
                }
            }
        }
    }

    if (!fRet)
    {
        *pszUniqueName = L'\0';
    }

    return fRet;
}

// Iterate through the shell items array and checks if at least 1 item has SFGAO_CANRENAME.
// We do not enumerate child items - only items the user selected.
bool ShellItemArrayContainsRenamableItem(_In_ IShellItemArray* shellItemArray)
{
    if (!shellItemArray)
    {
        return false;
    }

    CComPtr<IEnumShellItems> spesi;
    if (SUCCEEDED(shellItemArray->EnumItems(&spesi)) && spesi)
    {
        while (true)
        {
            ULONG celtFetched = 0;
            CComPtr<IShellItem> spsi;
            if (S_OK != spesi->Next(1, &spsi, &celtFetched))
            {
                break;
            }

            SFGAOF attrs = 0;
            if (spsi && SUCCEEDED(spsi->GetAttributes(SFGAO_CANRENAME, &attrs)) &&
                (attrs & SFGAO_CANRENAME))
            {
                return true;
            }
        }
    }

    return false;
}

// Iterate through the data source and checks if at least 1 item has SFGAO_CANRENAME.
// We do not enumerate child items - only items the user selected.
bool DataObjectContainsRenamableItem(_In_ IUnknown* dataSource)
{
    CComPtr<IShellItemArray> spsia;
    if (dataSource && SUCCEEDED(GetShellItemArrayFromDataObject(dataSource, &spsia)) && spsia)
    {
        return ShellItemArrayContainsRenamableItem(spsia);
    }
    return false;
}

HWND CreateMsgWindow(_In_ HINSTANCE hInst, _In_ WNDPROC pfnWndProc, _In_ void* p)
{
    WNDCLASS wc = { 0 };
    PCWSTR wndClassName = L"MsgWindow";

    wc.lpfnWndProc = DefWindowProc;
    wc.cbWndExtra = sizeof(void*);
    wc.hInstance = hInst;
    wc.hbrBackground = reinterpret_cast<HBRUSH>(COLOR_BTNFACE + 1);
    wc.lpszClassName = wndClassName;

    RegisterClass(&wc);

    HWND hwnd = CreateWindowEx(
        0, wndClassName, nullptr, 0, 0, 0, 0, 0, HWND_MESSAGE, 0, hInst, nullptr);
    if (hwnd)
    {
        SetWindowLongPtr(hwnd, 0, reinterpret_cast<LONG_PTR>(p));
        if (pfnWndProc)
        {
            SetWindowLongPtr(hwnd, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(pfnWndProc));
        }
    }

    return hwnd;
}

std::wstring GetRegString(const std::wstring& valueName, const std::wstring& subPath)
{
    wchar_t value[MAX_INPUT_STRING_LEN];
    value[0] = L'\0';
    DWORD type = REG_SZ;
    DWORD size = MAX_INPUT_STRING_LEN * sizeof(wchar_t);
    std::wstring completePath = std::wstring(c_rootRegPath) + subPath;
    if (SHGetValue(HKEY_CURRENT_USER, completePath.c_str(), valueName.c_str(), &type, value, &size) == ERROR_SUCCESS)
    {
        return std::wstring(value);
    }
    return std::wstring{};
}

unsigned int GetRegNumber(const std::wstring& valueName, unsigned int defaultValue)
{
    DWORD type = REG_DWORD;
    DWORD data = 0;
    DWORD size = sizeof(DWORD);
    if (SHGetValue(HKEY_CURRENT_USER, c_rootRegPath, valueName.c_str(), &type, &data, &size) == ERROR_SUCCESS)
    {
        return data;
    }
    return defaultValue;
}

void SetRegNumber(const std::wstring& valueName, unsigned int value)
{
    SHSetValue(HKEY_CURRENT_USER, c_rootRegPath, valueName.c_str(), REG_DWORD, &value, sizeof(value));
}

bool GetRegBoolean(const std::wstring& valueName, bool defaultValue)
{
    DWORD value = GetRegNumber(valueName.c_str(), defaultValue ? 1 : 0);
    return (value == 0) ? false : true;
}

void SetRegBoolean(const std::wstring& valueName, bool value)
{
    SetRegNumber(valueName, value ? 1 : 0);
}

bool LastModifiedTime(const std::wstring& filePath, FILETIME* lpFileTime)
{
    WIN32_FILE_ATTRIBUTE_DATA attr{};
    if (GetFileAttributesExW(filePath.c_str(), GetFileExInfoStandard, &attr))
    {
        *lpFileTime = attr.ftLastWriteTime;
        return true;
    }
    return false;
}

std::wstring CreateGuidStringWithoutBrackets()
{
    GUID guid;
    if (CoCreateGuid(&guid) == S_OK)
    {
        OLECHAR* guidString;
        if (StringFromCLSID(guid, &guidString) == S_OK)
        {
            std::wstring guidStr{ guidString };
            CoTaskMemFree(guidString);
            return guidStr.substr(1, guidStr.length() - 2);
        }
    }

    return L"";
}
