#include "pch.h"
#include "PowerRenameRegEx.h"
#include "Enumerating.h"
#include "Settings.h"
#include <new>
#include <regex>
#include <string>
#include <algorithm>
#include <boost/regex.hpp>
#include <helpers.h>

using std::conditional_t;

/// <summary>
/// Sanitizes the input string by replacing non-breaking spaces with regular spaces and
/// normalizes it to Unicode NFC (precomposed) form.
/// </summary>
/// <param name="input">The input wide string to sanitize and normalize. If empty, it is
/// returned unchanged.</param>
/// <returns>A new std::wstring containing the sanitized and NFC-normalized form of the
/// input. If normalization fails, the function returns the sanitized string (with non-
/// breaking spaces replaced) as-is.</returns>
static std::wstring SanitizeAndNormalize(const std::wstring& input)
{
    if (input.empty())
    {
        return input;
    }

    std::wstring sanitized = input;
    // Replace non-breaking spaces (0xA0) with regular spaces (0x20).
    std::replace(sanitized.begin(), sanitized.end(), L'\u00A0', L' ');

    // Normalize to NFC (Precomposed).
    // Get the size needed for the normalized string, including null terminator.
    int sizeEstimate = NormalizeString(NormalizationC, sanitized.c_str(), -1, nullptr, 0);
    if (sizeEstimate <= 0)
    {
        return sanitized; // Return unaltered if normalization fails.
    }

    // Perform the normalization.
    std::wstring normalized;
    normalized.resize(sizeEstimate);
    int actualSize = NormalizeString(NormalizationC, sanitized.c_str(), -1, &normalized[0], sizeEstimate);

    if (actualSize <= 0)
    {
        // Normalization failed, return sanitized string.
        return sanitized;
    }

    // Resize to actual size minus the null terminator.
    // actualSize includes the null terminator when input length is -1.
    normalized.resize(static_cast<size_t>(actualSize) - 1);

    return normalized;
}

IFACEMETHODIMP_(ULONG)
CPowerRenameRegEx::AddRef()
{
    return InterlockedIncrement(&m_refCount);
}

IFACEMETHODIMP_(ULONG)
CPowerRenameRegEx::Release()
{
    long refCount = InterlockedDecrement(&m_refCount);

    if (refCount == 0)
    {
        delete this;
    }
    return refCount;
}

IFACEMETHODIMP CPowerRenameRegEx::QueryInterface(_In_ REFIID riid, _Outptr_ void** ppv)
{
    static const QITAB qit[] = {
        QITABENT(CPowerRenameRegEx, IPowerRenameRegEx),
        { 0 }
    };
    return QISearch(this, qit, riid, ppv);
}

IFACEMETHODIMP CPowerRenameRegEx::Advise(_In_ IPowerRenameRegExEvents* regExEvents, _Out_ DWORD* cookie)
{
    CSRWExclusiveAutoLock lock(&m_lockEvents);
    m_cookie++;
    RENAME_REGEX_EVENT srre;
    srre.cookie = m_cookie;
    srre.pEvents = regExEvents;
    regExEvents->AddRef();
    m_renameRegExEvents.push_back(srre);

    *cookie = m_cookie;

    return S_OK;
}

IFACEMETHODIMP CPowerRenameRegEx::UnAdvise(_In_ DWORD cookie)
{
    HRESULT hr = E_FAIL;
    CSRWExclusiveAutoLock lock(&m_lockEvents);

    for (std::vector<RENAME_REGEX_EVENT>::iterator it = m_renameRegExEvents.begin(); it != m_renameRegExEvents.end(); ++it)
    {
        if (it->cookie == cookie)
        {
            hr = S_OK;
            it->cookie = 0;
            if (it->pEvents)
            {
                it->pEvents->Release();
                it->pEvents = nullptr;
            }
            break;
        }
    }

    return hr;
}

IFACEMETHODIMP CPowerRenameRegEx::GetSearchTerm(_Outptr_ PWSTR* searchTerm)
{
    *searchTerm = nullptr;
    CSRWSharedAutoLock lock(&m_lock);
    if (m_searchTerm)
    {
        return SHStrDup(m_searchTerm, searchTerm);
    }

    return S_OK;
}

IFACEMETHODIMP CPowerRenameRegEx::PutSearchTerm(_In_ PCWSTR searchTerm, bool forceRenaming)
{
    bool changed = false || forceRenaming;
    HRESULT hr = S_OK;
    if (searchTerm)
    {
        std::wstring normalizedSearchTerm = SanitizeAndNormalize(searchTerm);

        CSRWExclusiveAutoLock lock(&m_lock);
        if (m_searchTerm == nullptr || wcscmp(normalizedSearchTerm.c_str(), m_searchTerm) != 0)
        {
            changed = true;
            CoTaskMemFree(m_searchTerm);
            if (normalizedSearchTerm.empty())
            {
                m_searchTerm = NULL;
            }
            else
            {
                hr = SHStrDup(normalizedSearchTerm.c_str(), &m_searchTerm);
            }

            if (SUCCEEDED(hr))
            {
                _ValidateSearchTerm();
            }
        }
    }

    if (SUCCEEDED(hr) && changed)
    {
        _OnSearchTermChanged();
    }

    return hr;
}

IFACEMETHODIMP CPowerRenameRegEx::GetSearchTermValid(_Out_ bool* valid)
{
    if (!valid)
    {
        return E_POINTER;
    }

    CSRWSharedAutoLock lock(&m_lock);
    *valid = m_searchTermValid;
    return S_OK;
}

// Called with m_lock held exclusively. Validate when the input changes, not
// once for every file; incomplete expressions are ordinary editing states.
void CPowerRenameRegEx::_ValidateSearchTerm()
{
    m_searchTermValid = true;
    if (!(m_flags & UseRegularExpressions) || !m_searchTerm || !*m_searchTerm)
    {
        return;
    }

    try
    {
        if (_useBoostLib)
        {
            const auto options = boost::wregex::ECMAScript | ((m_flags & CaseSensitive) ? boost::wregex::flag_type{} : boost::wregex::icase);
            const boost::wregex pattern(m_searchTerm, options);
        }
        else
        {
            const auto options = std::wregex::ECMAScript | ((m_flags & CaseSensitive) ? std::wregex::flag_type{} : std::wregex::icase);
            const std::wregex pattern(m_searchTerm, options);
        }
    }
    catch (const std::regex_error&)
    {
        m_searchTermValid = false;
    }
    catch (const boost::regex_error&)
    {
        m_searchTermValid = false;
    }
}

IFACEMETHODIMP CPowerRenameRegEx::GetReplaceTerm(_Outptr_ PWSTR* replaceTerm)
{
    *replaceTerm = nullptr;
    CSRWSharedAutoLock lock(&m_lock);
    if (m_replaceTerm)
    {
        return SHStrDup(m_replaceTerm, replaceTerm);
    }

    return S_OK;
}

// Called with m_lock held exclusively. Resolves each BraceToken once without regex so
// Replace() does not re-parse replacement syntax for every file.
void CPowerRenameRegEx::_UpdateParsedReplaceTokens()
{
    m_parsedTokens.clear();
    const bool enumerate = (m_flags & EnumerateItems) != 0;
    const bool randomize = (m_flags & RandomizeItems) != 0;
    const auto tokens = PowerRenameLib::ParseReplacementTokens(m_RawReplaceTerm, m_flags);
    m_parsedTokens.reserve(tokens.size());
    for (const auto& token : tokens)
    {
        ParsedReplacementToken parsed;
        parsed.token = token;
        if (token.kind == PowerRenameLib::ReplacementTokenKind::BraceToken)
        {
            // When both flags are enabled, a valid randomizer wins over the default enumerator.
            if (randomize)
            {
                const auto options = ParseRandomizerContent(token.value);
                if (options.isValid())
                {
                    parsed.randomizer.emplace(options);
                }
            }

            if (!parsed.randomizer.has_value() && enumerate)
            {
                parsed.enumerator.emplace(ParseEnumContent(token.value));
            }

            if (!parsed.randomizer.has_value() && !parsed.enumerator.has_value())
            {
                parsed.token.kind = PowerRenameLib::ReplacementTokenKind::Literal;
                parsed.token.value = token.raw;
            }
        }

        m_parsedTokens.push_back(std::move(parsed));
    }
}

IFACEMETHODIMP CPowerRenameRegEx::PutReplaceTerm(_In_ PCWSTR replaceTerm, bool forceRenaming)
{
    bool changed = false || forceRenaming;
    HRESULT hr = S_OK;
    if (replaceTerm)
    {
        std::wstring normalizedReplaceTerm = SanitizeAndNormalize(replaceTerm);

        CSRWExclusiveAutoLock lock(&m_lock);
        if (m_replaceTerm == nullptr || wcscmp(normalizedReplaceTerm.c_str(), m_RawReplaceTerm.c_str()) != 0)
        {
            PWSTR newReplaceTerm = nullptr;
            hr = SHStrDup(normalizedReplaceTerm.c_str(), &newReplaceTerm);
            if (SUCCEEDED(hr))
            {
                changed = true;
                CoTaskMemFree(m_replaceTerm);
                m_replaceTerm = newReplaceTerm;
                m_RawReplaceTerm = std::move(normalizedReplaceTerm);
                _UpdateParsedReplaceTokens();
            }
        }
    }

    if (SUCCEEDED(hr) && changed)
    {
        _OnReplaceTermChanged();
    }

    return hr;
}

IFACEMETHODIMP CPowerRenameRegEx::GetFlags(_Out_ DWORD* flags)
{
    CSRWSharedAutoLock lock(&m_lock);
    *flags = m_flags;
    return S_OK;
}

IFACEMETHODIMP CPowerRenameRegEx::PutFlags(_In_ DWORD flags)
{
    bool changed = false;
    {
        CSRWExclusiveAutoLock lock(&m_lock);
        if (m_flags != flags)
        {
            changed = true;
            constexpr DWORD tokenAffectingFlags = EnumerateItems | RandomizeItems | UseRegularExpressions;
            const bool refreshTokens = ((m_flags & tokenAffectingFlags) != (flags & tokenAffectingFlags));

            m_flags = flags;
            _ValidateSearchTerm();

            if (refreshTokens)
            {
                _UpdateParsedReplaceTokens();
            }
        }
    }
    if (changed)
    {
        _OnFlagsChanged();
    }
    return S_OK;
}

IFACEMETHODIMP CPowerRenameRegEx::PutFileTime(_In_ SYSTEMTIME fileTime)
{
    bool changed = false;
    {
        CSRWExclusiveAutoLock lock(&m_lock);
        FILETIME ft1;
        FILETIME ft2;

        SystemTimeToFileTime(&m_fileTime, &ft1);
        SystemTimeToFileTime(&fileTime, &ft2);

        if (ft2.dwLowDateTime != ft1.dwLowDateTime || ft2.dwHighDateTime != ft1.dwHighDateTime)
        {
            m_fileTime = fileTime;
            m_useFileTime = true;
            changed = true;
        }
    }
    if (changed)
    {
        _OnFileTimeChanged();
    }
    return S_OK;
}

IFACEMETHODIMP CPowerRenameRegEx::ResetFileTime()
{
    {
        CSRWExclusiveAutoLock lock(&m_lock);
        SYSTEMTIME ZERO = { 0 };
        m_fileTime = ZERO;
        m_useFileTime = false;
    }
    _OnFileTimeChanged();
    return S_OK;
}

IFACEMETHODIMP CPowerRenameRegEx::PutMetadataPatterns(_In_ const PowerRenameLib::MetadataPatternMap& patterns)
{
    {
        CSRWExclusiveAutoLock lock(&m_lock);
        m_metadataPatterns = patterns;
        m_useMetadata = true;
    }
    _OnMetadataChanged();
    return S_OK;
}

IFACEMETHODIMP CPowerRenameRegEx::ResetMetadata()
{
    {
        CSRWExclusiveAutoLock lock(&m_lock);
        m_metadataPatterns.clear();
        m_useMetadata = false;
    }
    _OnMetadataChanged();
    return S_OK;
}

HRESULT CPowerRenameRegEx::s_CreateInstance(_Outptr_ IPowerRenameRegEx** renameRegEx)
{
    *renameRegEx = nullptr;

    CPowerRenameRegEx* newRenameRegEx = new CPowerRenameRegEx();
    HRESULT hr = E_OUTOFMEMORY;
    if (newRenameRegEx)
    {
        hr = newRenameRegEx->QueryInterface(IID_PPV_ARGS(renameRegEx));
        newRenameRegEx->Release();
    }
    return hr;
}

HRESULT CPowerRenameRegEx::s_CreateInstance(bool useBoostLib, _Outptr_ IPowerRenameRegEx** renameRegEx)
{
    if (!renameRegEx)
    {
        return E_POINTER;
    }

    *renameRegEx = nullptr;

    CPowerRenameRegEx* newRenameRegEx = new (std::nothrow) CPowerRenameRegEx(useBoostLib);
    HRESULT hr = E_OUTOFMEMORY;
    if (newRenameRegEx)
    {
        hr = newRenameRegEx->QueryInterface(IID_PPV_ARGS(renameRegEx));
        newRenameRegEx->Release();
    }
    return hr;
}

CPowerRenameRegEx::CPowerRenameRegEx() :
    CPowerRenameRegEx(false)
{
    _useBoostLib = CSettingsInstance().GetUseBoostLib();
}

CPowerRenameRegEx::CPowerRenameRegEx(bool useBoostLib) :
    _useBoostLib(useBoostLib),
    m_refCount(1)
{
    // Init to empty strings
    SHStrDup(L"", &m_searchTerm);
    SHStrDup(L"", &m_replaceTerm);
}

CPowerRenameRegEx::~CPowerRenameRegEx()
{
    CoTaskMemFree(m_searchTerm);
    CoTaskMemFree(m_replaceTerm);
}

template<bool Std, class Regex = conditional_t<Std, std::wregex, boost::wregex>, class Options = decltype(Regex::icase)>
static std::pair<std::wstring, bool> RegexReplaceTokens(
    const std::wstring& source,
    const std::wstring& searchTerm,
    const std::vector<PowerRenameLib::ReplacementToken>& tokens,
    const std::vector<std::wstring>& expandedValues,
    const bool matchAll,
    const bool caseInsensitive)
{
    Regex pattern(searchTerm, Options::ECMAScript | (caseInsensitive ? Options::icase : Options{}));

    if constexpr (Std)
    {
        // Use std::regex_replace so zero-length match iteration (e.g. ".*" with MatchAllOccurrences)
        // matches MSVC's exact <regex> contract. In ECMAScript format_default, only '$' is special
        // and "$01" reads strictly two digits, so escaping '$' -> "$$" on non-capture tokens
        // prevents any reinterpretation of generated or literal text.
        std::wstring format;
        for (size_t i = 0; i < tokens.size(); ++i)
        {
            if (tokens[i].kind == PowerRenameLib::ReplacementTokenKind::RegexCapture)
            {
                format.append(tokens[i].value);
            }
            else
            {
                for (const wchar_t ch : expandedValues[i])
                {
                    if (ch == L'$')
                    {
                        format.push_back(L'$');
                    }
                    format.push_back(ch);
                }
            }
        }
        const auto flags = matchAll ? std::regex_constants::match_default : std::regex_constants::format_first_only;
        return { std::regex_replace(source, pattern, format, flags), std::regex_search(source, pattern) };
    }
    else
    {
        // Boost format_default interprets backslashes, parentheses, colons, and question marks in
        // addition to '$', so only RegexCapture tokens are passed to match.format().
        boost::wsregex_iterator it(source.cbegin(), source.cend(), pattern);
        boost::wsregex_iterator end;
        if (it == end)
        {
            return { source, false };
        }

        std::wstring output;
        auto lastPos = source.cbegin();
        for (; it != end; ++it)
        {
            const auto& match = *it;
            output.append(match.prefix().first, match.prefix().second);
            for (size_t i = 0; i < tokens.size(); ++i)
            {
                if (tokens[i].kind == PowerRenameLib::ReplacementTokenKind::RegexCapture)
                {
                    output.append(match.format(tokens[i].value, boost::regex_constants::format_default));
                }
                else
                {
                    output.append(expandedValues[i]);
                }
            }
            lastPos = match.suffix().first;
            if (!matchAll)
            {
                break;
            }
        }
        output.append(lastPos, source.cend());
        return { output, true };
    }
}

static constexpr std::array RegexReplaceDispatch = { RegexReplaceTokens<true>, RegexReplaceTokens<false> };

HRESULT CPowerRenameRegEx::Replace(_In_ PCWSTR source, _Outptr_ PWSTR* result, unsigned long& enumIndex)
{
    *result = nullptr;

    CSRWSharedAutoLock lock(&m_lock);
    HRESULT hr = S_OK;
    if (!m_searchTermValid)
    {
        return PowerRenameInvalidRegularExpression;
    }

    if (!(m_searchTerm && wcslen(m_searchTerm) > 0 && source && wcslen(source) > 0))
    {
        return hr;
    }

    std::wstring normalizedSource = SanitizeAndNormalize(source);

    std::wstring res = normalizedSource;
    try
    {
        // TODO: creating the regex could be costly.  May want to cache this.
        // Expand every pre-parsed token independently into expandedValues before applying
        // the search/replace. Generated text is never fed back into token parsing, and
        // counter/randomizer values are evaluated once per file (even with MatchAllOccurrences).
        std::vector<PowerRenameLib::ReplacementToken> rawTokens;
        std::vector<std::wstring> expandedValues;
        rawTokens.reserve(m_parsedTokens.size());
        expandedValues.reserve(m_parsedTokens.size());

        bool localeInitialized = false;
        wchar_t localeName[LOCALE_NAME_MAX_LENGTH] = {};
        std::array<wchar_t, MAX_PATH> buffer{};

        for (const auto& parsed : m_parsedTokens)
        {
            rawTokens.push_back(parsed.token);
            std::wstring value;
            switch (parsed.token.kind)
            {
            case PowerRenameLib::ReplacementTokenKind::Literal:
                value = parsed.token.value;
                break;
            case PowerRenameLib::ReplacementTokenKind::Date:
                if (m_useFileTime)
                {
                    if (!localeInitialized)
                    {
                        try
                        {
                            std::locale::global(std::locale(""));
                        }
                        catch (const std::runtime_error&)
                        {
                        }
                        if (GetUserDefaultLocaleName(localeName, LOCALE_NAME_MAX_LENGTH) == 0)
                        {
                            StringCchCopy(localeName, LOCALE_NAME_MAX_LENGTH, L"en-US");
                        }
                        localeInitialized = true;
                    }
                    value = PowerRenameLib::FormatDateToken(parsed.token.value, m_fileTime, localeName);
                }
                else
                {
                    value = parsed.token.raw;
                }
                break;
            case PowerRenameLib::ReplacementTokenKind::Metadata:
                if (m_useMetadata)
                {
                    const auto it = m_metadataPatterns.find(parsed.token.value);
                    value = (it != m_metadataPatterns.end() && !it->second.empty()) ? it->second : parsed.token.raw;
                }
                else
                {
                    value = parsed.token.raw;
                }
                break;
            case PowerRenameLib::ReplacementTokenKind::BraceToken:
                if (parsed.randomizer.has_value())
                {
                    const std::string randomValue = parsed.randomizer->randomize();
                    value.assign(randomValue.begin(), randomValue.end());
                }
                else if (parsed.enumerator.has_value())
                {
                    const size_t written = parsed.enumerator->printTo(buffer.data(), buffer.size(), enumIndex);
                    if (written > 0 && written < buffer.size())
                    {
                        value.assign(buffer.data(), written);
                    }
                }
                break;
            case PowerRenameLib::ReplacementTokenKind::RegexCapture:
                break;
            }
            expandedValues.push_back(std::move(value));
        }

        std::wstring sourceToUse = normalizedSource;
        sourceToUse.reserve(MAX_PATH);
        std::wstring searchTerm(m_searchTerm);

        bool shouldIncrementCounter = false;
        const bool isCaseInsensitive = !(m_flags & CaseSensitive);

        if (m_flags & UseRegularExpressions)
        {
            auto regexResult = RegexReplaceDispatch[_useBoostLib](
                sourceToUse,
                searchTerm,
                rawTokens,
                expandedValues,
                (m_flags & MatchAllOccurrences) != 0,
                isCaseInsensitive);
            res = std::move(regexResult.first);
            shouldIncrementCounter = regexResult.second;
        }
        else
        {
            std::wstring replaceTerm;
            for (const auto& value : expandedValues)
            {
                replaceTerm.append(value);
            }

            // Simple search and replace.
            size_t pos = 0;
            do
            {
                pos = _Find(sourceToUse, searchTerm, isCaseInsensitive, pos);
                if (pos != std::string::npos)
                {
                    res = sourceToUse.replace(pos, searchTerm.length(), replaceTerm);
                    pos += replaceTerm.length();
                    shouldIncrementCounter = true;
                }
                if (!(m_flags & MatchAllOccurrences))
                {
                    break;
                }
            } while (pos != std::string::npos);
        }
        hr = SHStrDup(res.c_str(), result);

        if (shouldIncrementCounter)
            enumIndex++;
    }
    catch (const std::regex_error&)
    {
        hr = PowerRenameInvalidRegularExpression;
    }
    catch (const boost::regex_error&)
    {
        hr = PowerRenameInvalidRegularExpression;
    }
    return hr;
}

size_t CPowerRenameRegEx::_Find(std::wstring data, std::wstring toSearch, bool caseInsensitive, size_t pos)
{
    if (caseInsensitive)
    {
        // Convert to lower
        std::transform(data.begin(), data.end(), data.begin(), ::towlower);
        std::transform(toSearch.begin(), toSearch.end(), toSearch.begin(), ::towlower);
    }

    // Find sub string position in given string starting at position pos
    return data.find(toSearch, pos);
}

void CPowerRenameRegEx::_OnSearchTermChanged()
{
    CSRWSharedAutoLock lock(&m_lockEvents);

    for (auto it : m_renameRegExEvents)
    {
        if (it.pEvents)
        {
            it.pEvents->OnSearchTermChanged(m_searchTerm);
        }
    }
}

void CPowerRenameRegEx::_OnReplaceTermChanged()
{
    CSRWSharedAutoLock lock(&m_lockEvents);

    for (auto it : m_renameRegExEvents)
    {
        if (it.pEvents)
        {
            it.pEvents->OnReplaceTermChanged(m_replaceTerm);
        }
    }
}

void CPowerRenameRegEx::_OnFlagsChanged()
{
    CSRWSharedAutoLock lock(&m_lockEvents);

    for (auto it : m_renameRegExEvents)
    {
        if (it.pEvents)
        {
            it.pEvents->OnFlagsChanged(m_flags);
        }
    }
}

void CPowerRenameRegEx::_OnFileTimeChanged()
{
    CSRWSharedAutoLock lock(&m_lockEvents);

    for (auto it : m_renameRegExEvents)
    {
        if (it.pEvents)
        {
            it.pEvents->OnFileTimeChanged(m_fileTime);
        }
    }
}

void CPowerRenameRegEx::_OnMetadataChanged()
{
    CSRWSharedAutoLock lock(&m_lockEvents);

    for (auto it : m_renameRegExEvents)
    {
        if (it.pEvents)
        {
            it.pEvents->OnMetadataChanged();
        }
    }
}

PowerRenameLib::MetadataType CPowerRenameRegEx::_GetMetadataTypeFromFlags() const
{
    if (m_flags & MetadataSourceXMP)
        return PowerRenameLib::MetadataType::XMP;

    // Default to EXIF
    return PowerRenameLib::MetadataType::EXIF;
}

// Interface method implementation
IFACEMETHODIMP CPowerRenameRegEx::GetMetadataType(_Out_ PowerRenameLib::MetadataType* metadataType)
{
    if (metadataType == nullptr)
        return E_POINTER;

    CSRWSharedAutoLock lock(&m_lock);
    *metadataType = _GetMetadataTypeFromFlags();
    return S_OK;
}

// Convenience method for internal use
PowerRenameLib::MetadataType CPowerRenameRegEx::GetMetadataType() const
{
    CSRWSharedAutoLock lock(&m_lock);
    return _GetMetadataTypeFromFlags();
}
