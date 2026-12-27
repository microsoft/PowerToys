//#undef TESTS_PARTIAL // Uncomment temporarily to make intellisense work in this file.
#ifndef TESTS_PARTIAL
#include "CppUnitTestInclude.h"
#include <PowerRenameInterfaces.h>
#include <PowerRenameRegEx.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;
namespace PowerRenameRegExTests
{
TEST_CLASS (SimpleTests)
{
public:
    static constexpr bool UseBoostLib = false;
#endif

struct SearchReplaceExpected
{
    PCWSTR search;
    PCWSTR replace;
    PCWSTR test;
    PCWSTR expected;
};

TEST_METHOD (VerifyExplicitFactoryRejectsNullOutput)
{
    HRESULT hr = E_UNEXPECTED;
    DWORD exceptionCode = 0;
    __try
    {
        hr = CPowerRenameRegEx::s_CreateInstance(UseBoostLib, nullptr);
    }
    __except (GetExceptionCode() == EXCEPTION_ACCESS_VIOLATION ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH)
    {
        exceptionCode = GetExceptionCode();
    }
    Assert::AreEqual(DWORD{ 0 }, exceptionCode, L"The explicit factory must reject null output without an access violation.");
    Assert::AreEqual(E_POINTER, hr);
}

TEST_METHOD (GeneralReplaceTest)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"foo") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"big") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"bigbar", result);
    CoTaskMemFree(result);
}

TEST_METHOD (ReplaceNoMatch)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"notfound") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"big") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar", result);
    CoTaskMemFree(result);
}

TEST_METHOD (InvalidExpressionIsValidationFailure)
{
    CComPtr<IPowerRenameRegEx> regex;
    Assert::IsTrue(SUCCEEDED(CPowerRenameRegEx::s_CreateInstance(&regex)));
    Assert::IsTrue(SUCCEEDED(regex->PutReplaceTerm(L"bar")));
    Assert::IsTrue(SUCCEEDED(regex->PutFlags(UseRegularExpressions)));

    for (const auto* expression : { L"(", L"[", L"*" })
    {
        Assert::IsTrue(SUCCEEDED(regex->PutSearchTerm(expression)));
        bool valid = true;
        Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
        Assert::IsFalse(valid);

        PWSTR result = nullptr;
        unsigned long index = 7;
        Assert::IsTrue(regex->Replace(L"foo.txt", &result, index) == PowerRenameInvalidRegularExpression);
        Assert::IsNull(result);
        Assert::AreEqual(7UL, index);
    }

    Assert::IsTrue(SUCCEEDED(regex->PutSearchTerm(L"(foo)")));
    bool valid = false;
    Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
    Assert::IsTrue(valid);
    PWSTR result = nullptr;
    unsigned long index = 0;
    Assert::IsTrue(SUCCEEDED(regex->Replace(L"foo.txt", &result, index)));
    Assert::IsNotNull(result);
    Assert::IsTrue(wcscmp(L"bar.txt", result) == 0);
    CoTaskMemFree(result);
}

TEST_METHOD (RegexValidationUsesSelectedEngine)
{
    CComPtr<IPowerRenameRegEx> regex;
    Assert::IsTrue(SUCCEEDED(CPowerRenameRegEx::s_CreateInstance(&regex)));
    Assert::IsTrue(SUCCEEDED(regex->PutFlags(UseRegularExpressions)));
    Assert::IsTrue(SUCCEEDED(regex->PutSearchTerm(L"(?<=foo)bar")));
    bool valid = false;
    Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
    Assert::AreEqual(CSettingsInstance().GetUseBoostLib(), valid, L"Lookbehind is valid only with Boost.");
    Assert::IsTrue(SUCCEEDED(regex->PutFlags(UseRegularExpressions | CaseSensitive)));
    Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
    Assert::AreEqual(CSettingsInstance().GetUseBoostLib(), valid);
}

TEST_METHOD (RegexValidationTracksModeAndEmptySearch)
{
    CComPtr<IPowerRenameRegEx> regex;
    Assert::IsTrue(SUCCEEDED(CPowerRenameRegEx::s_CreateInstance(&regex)));
    Assert::IsTrue(SUCCEEDED(regex->PutSearchTerm(L"(")));
    bool valid = false;
    Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
    Assert::IsTrue(valid, L"Plain text does not require regex validation.");

    Assert::IsTrue(SUCCEEDED(regex->PutFlags(UseRegularExpressions)));
    Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
    Assert::IsFalse(valid);
    Assert::IsTrue(SUCCEEDED(regex->PutFlags(0)));
    Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
    Assert::IsTrue(valid);

    Assert::IsTrue(SUCCEEDED(regex->PutFlags(UseRegularExpressions)));
    Assert::IsTrue(SUCCEEDED(regex->PutSearchTerm(L"")));
    Assert::IsTrue(SUCCEEDED(regex->GetSearchTermValid(&valid)));
    Assert::IsTrue(valid, L"Empty search remains valid for formatting-only operations.");
}

TEST_METHOD (ReplaceNoSearchOrReplaceTerm)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    PWSTR result = nullptr;
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::IsTrue(result == nullptr);
    CoTaskMemFree(result);
}

TEST_METHOD (ReplaceNoReplaceTerm)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"foo") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"bar", result);
    CoTaskMemFree(result);
}

TEST_METHOD (ReplaceEmptyStringReplaceTerm)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"foo") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"bar", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyDefaultFlags)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = 0;
    Assert::IsTrue(renameRegEx->GetFlags(&flags) == S_OK);
    Assert::IsTrue(flags == 0);
}

TEST_METHOD (VerifyCaseSensitiveSearch)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = CaseSensitive;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    SearchReplaceExpected sreTable[] = {
        { L"Foo", L"Foo", L"FooBar", L"FooBar" },
        { L"Foo", L"boo", L"FooBar", L"booBar" },
        { L"Foo", L"boo", L"foobar", L"foobar" },
        { L"123", L"654", L"123456", L"654456" },
        { L"mixed", L"XXX", L"MixedCase.txt", L"MixedCase.txt" },
    };

    for (int i = 0; i < ARRAYSIZE(sreTable); i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::IsTrue(wcscmp(result, sreTable[i].expected) == 0);
        CoTaskMemFree(result);
    }
}

TEST_METHOD (VerifyReplaceFirstOnly)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = 0;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    SearchReplaceExpected sreTable[] = {
        { L"B", L"BB", L"ABA", L"ABBA" },
        { L"B", L"A", L"ABBBA", L"AABBA" },
        { L"B", L"BBB", L"ABABAB", L"ABBBABAB" },
        { L"A", L"B", L"Foo_A_A_A.txt", L"Foo_B_A_A.txt" },
        { L"mixed", L"XXX", L"MixedCase.txt", L"XXXCase.txt" },
    };

    for (int i = 0; i < ARRAYSIZE(sreTable); i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::IsTrue(wcscmp(result, sreTable[i].expected) == 0);
        CoTaskMemFree(result);
    }
}

TEST_METHOD (VerifyReplaceAll)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = MatchAllOccurrences;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    SearchReplaceExpected sreTable[] = {
        { L"B", L"BB", L"ABA", L"ABBA" },
        { L"B", L"A", L"ABBBA", L"AAAAA" },
        { L"B", L"BBB", L"ABABAB", L"ABBBABBBABBB" },
        { L"A", L"B", L"Foo_A_A_A.txt", L"Foo_B_B_B.txt" },
    };

    for (int i = 0; i < ARRAYSIZE(sreTable); i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::IsTrue(wcscmp(result, sreTable[i].expected) == 0);
        CoTaskMemFree(result);
    }
}

TEST_METHOD (VerifyReplaceAllCaseInsensitive)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = MatchAllOccurrences | CaseSensitive;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    SearchReplaceExpected sreTable[] = {
        { L"B", L"BB", L"ABA", L"ABBA" },
        { L"B", L"A", L"ABBBA", L"AAAAA" },
        { L"B", L"BBB", L"ABABAB", L"ABBBABBBABBB" },
        { L"b", L"BBB", L"AbABAb", L"ABBBABABBB" },
    };

    for (int i = 0; i < ARRAYSIZE(sreTable); i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::IsTrue(wcscmp(result, sreTable[i].expected) == 0);
        CoTaskMemFree(result);
    }
}

TEST_METHOD (VerifyReplaceFirstOnlyUseRegEx)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    SearchReplaceExpected sreTable[] = {
        { L"B", L"BB", L"ABA", L"ABBA" },
        { L"B", L"A", L"ABBBA", L"AABBA" },
        { L"B", L"BBB", L"ABABAB", L"ABBBABAB" },
    };

    for (int i = 0; i < ARRAYSIZE(sreTable); i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::IsTrue(wcscmp(result, sreTable[i].expected) == 0);
        CoTaskMemFree(result);
    }
}

TEST_METHOD (VerifyReplaceAllUseRegEx)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = MatchAllOccurrences | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    SearchReplaceExpected sreTable[] = {
        { L"B", L"BB", L"ABA", L"ABBA" },
        { L"B", L"A", L"ABBBA", L"AAAAA" },
        { L"B", L"BBB", L"ABABAB", L"ABBBABBBABBB" },
    };

    for (int i = 0; i < ARRAYSIZE(sreTable); i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::IsTrue(wcscmp(result, sreTable[i].expected) == 0);
        CoTaskMemFree(result);
    }
}

TEST_METHOD (VerifyReplaceAllUseRegExCaseSensitive)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = MatchAllOccurrences | UseRegularExpressions | CaseSensitive;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    SearchReplaceExpected sreTable[] = {
        { L"B", L"BB", L"ABA", L"ABBA" },
        { L"B", L"A", L"ABBBA", L"AAAAA" },
        { L"b", L"BBB", L"AbABAb", L"ABBBABABBB" },
    };

    for (int i = 0; i < ARRAYSIZE(sreTable); i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::IsTrue(wcscmp(result, sreTable[i].expected) == 0);
        CoTaskMemFree(result);
    }
}

void VerifyReplaceFirstWildcard(SearchReplaceExpected sreTable[], int tableSize, DWORD flags)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    for (int i = 0; i < tableSize; i++)
    {
        PWSTR result = nullptr;
        Assert::IsTrue(renameRegEx->PutSearchTerm(sreTable[i].search) == S_OK);
        Assert::IsTrue(renameRegEx->PutReplaceTerm(sreTable[i].replace) == S_OK);
        unsigned long index = {};
        Assert::IsTrue(renameRegEx->Replace(sreTable[i].test, &result, index) == S_OK);
        Assert::AreEqual(sreTable[i].expected, result);
        CoTaskMemFree(result);
    }
}

TEST_METHOD (VerifyChecklistCapturesAndLiteralDollar)
{
    SearchReplaceExpected captures[] = {
        { L"(.*).png", L"foo_$1.png", L"IMG_001.png", L"foo_IMG_001.png" },
        { L"(.*).png", L"foo_$1.png", L"IMG_002.png", L"foo_IMG_002.png" },
        { L"(.*).png", L"foo_$1.png", L"IMG_003.png", L"foo_IMG_003.png" },
    };
    VerifyReplaceFirstWildcard(captures, ARRAYSIZE(captures), UseRegularExpressions);

    SearchReplaceExpected literal[] = {
        { L"IMG_001", L"$1", L"IMG_001.png", L"$1.png" },
    };
    VerifyReplaceFirstWildcard(literal, ARRAYSIZE(literal), 0);
}

TEST_METHOD (VerifyChecklistLookbehindAndRegexRecovery)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(UseRegularExpressions));
    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"(?<=t)est"));
    Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(L"X"));
    const SearchReplaceExpected cases[] = {
        { nullptr, nullptr, L"test.txt", L"tX.txt" },
        { nullptr, nullptr, L"nest.txt", L"nest.txt" },
    };
    for (const auto& testCase : cases)
    {
        CComHeapPtr<wchar_t> result;
        unsigned long index = 0;
        const HRESULT hr = renameRegEx->Replace(testCase.test, &result, index);
        Assert::AreEqual(UseBoostLib ? S_OK : PowerRenameInvalidRegularExpression, hr);
        if (SUCCEEDED(hr))
        {
            Assert::AreEqual(testCase.expected, static_cast<PCWSTR>(result));
        }
        else
        {
            Assert::IsNull(static_cast<PCWSTR>(result));
            Assert::AreEqual(0UL, index);
        }
    }

    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"test"));
    CComHeapPtr<wchar_t> recovered;
    unsigned long index = 0;
    Assert::AreEqual(S_OK, renameRegEx->Replace(L"test.txt", &recovered, index));
    Assert::AreEqual(L"X.txt", static_cast<PCWSTR>(recovered));
    Assert::AreEqual(1UL, index);
}

TEST_METHOD (VerifyChecklistCounterSequenceAndNonConsumingNoMatch)
{
    const struct
    {
        PCWSTR replacement;
        PCWSTR expected[5];
        unsigned long count;
    } cases[] = {
        { L"item_${start=10,increment=2,padding=4}", { L"item_0010", L"item_0012", L"item_0014", L"item_0016", L"item_0018" }, 5 },
        { L"item_${start=10,increment=0,padding=4}", { L"item_0010", L"item_0010", L"item_0010" }, 3 },
        { L"item_${start=10,increment=-2,padding=4}", { L"item_0010", L"item_0008", L"item_0006" }, 3 },
    };
    for (const auto& testCase : cases)
    {
        CComPtr<IPowerRenameRegEx> renameRegEx;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
        Assert::AreEqual(S_OK, renameRegEx->PutFlags(EnumerateItems));
        Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(testCase.replacement));
        unsigned long index = 0;
        for (unsigned long i = 0; i < testCase.count; ++i)
        {
            CComHeapPtr<wchar_t> result;
            Assert::AreEqual(S_OK, renameRegEx->Replace(L"file", &result, index));
            Assert::AreEqual(testCase.expected[i], static_cast<PCWSTR>(result));
            Assert::AreEqual(i + 1, index);
        }
        CComHeapPtr<wchar_t> unchanged;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"keep", &unchanged, index));
        Assert::AreEqual(L"keep", static_cast<PCWSTR>(unchanged));
        Assert::AreEqual(testCase.count, index);
    }
}

TEST_METHOD (VerifyEnumerationFlagChangesRefreshExistingReplacement)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(0));
    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"orig"));
    Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(L"item_${start=10}"));
    const struct
    {
        DWORD flags;
        PCWSTR expected;
    } cases[] = {
        { 0, L"item_${start=10}" },
        { EnumerateItems, L"item_10" },
        { 0, L"item_${start=10}" },
        { EnumerateItems, L"item_10" },
    };
    for (const auto& testCase : cases)
    {
        Assert::AreEqual(S_OK, renameRegEx->PutFlags(testCase.flags));
        CComHeapPtr<wchar_t> result;
        unsigned long index = 0;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig", &result, index));
        Assert::IsNotNull(static_cast<PCWSTR>(result));
        Assert::AreEqual(testCase.expected, static_cast<PCWSTR>(result));
        Assert::AreEqual(1UL, index);
    }
}

TEST_METHOD (VerifyTokensAreRecognizedBeforeCounterExpansion)
{
    const struct
    {
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        { L"$Y${}YYY", L"60YYY" },
        { L"$CAMERA_${}MAKE", L"$CAMERA_0MAKE" },
        { L"$YYYY${}$MM", L"2026012" },
    };
    for (const DWORD flags : { DWORD{ EnumerateItems }, DWORD{ EnumerateItems | UseRegularExpressions } })
    {
        for (const auto& test : cases)
        {
            CComPtr<IPowerRenameRegEx> engine;
            Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
            Assert::AreEqual(S_OK, engine->PutFlags(flags));
            Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
            Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
            Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
            Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"Camera" } }));
            unsigned long index = 0;
            CComHeapPtr<wchar_t> result;
            Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
            Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
            Assert::AreEqual(1UL, index, test.replacement);
        }
    }
}

TEST_METHOD (VerifyNestedCounterExpressionRemainsLiteral)
{
    const struct
    {
        DWORD flags;
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        { EnumerateItems, L"${start=1${padding=3}}_${}", L"${start=1${padding=3}}_0" },
        { EnumerateItems | UseRegularExpressions, L"${start=1${padding=3}}_${}", L"${start=1${padding=3}}_0" },
        { EnumerateItems, L"{${start=1${padding=3}}}", L"{${start=1${padding=3}}}" },
        { EnumerateItems | UseRegularExpressions, L"{${start=1${padding=3}}}", L"{${start=1${padding=3}}}" },
        // Unclosed outer "${" stays literal without poisoning inner or trailing tokens.
        { EnumerateItems, L"${start=1${padding=3}", L"${start=1000" },
        { EnumerateItems, L"${open_${}", L"${open_0" },
        { EnumerateItems, L"${open_${}_$YYYY", L"${open_0_2026" },
        { EnumerateItems, L"${a{b}_${}", L"${a{b}_0" },
        { EnumerateItems, L"$${open_${}}", L"${open_0}" },
        { EnumerateItems | UseRegularExpressions, L"$${start=1${padding=3}}", L"${start=1000}" },
        { EnumerateItems | UseRegularExpressions, L"$$${start=1${padding=3}}", L"$${start=1${padding=3}}" },
        { EnumerateItems, L"${incomplete_$YYYY", L"${incomplete_2026" },
        { EnumerateItems, L"{${padding=3}}", L"{000}" },
        { EnumerateItems, L"{${}}", L"{0}" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(test.flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }

    // Repeated unclosed "${" sequences (with and without trailing "}") stay linear and literal/well-defined.
    std::wstring repeatedUnclosed;
    repeatedUnclosed.reserve(4002);
    for (size_t i = 0; i < 2000; ++i)
    {
        repeatedUnclosed.append(L"${");
    }
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(EnumerateItems));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(repeatedUnclosed.c_str()));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
        Assert::AreEqual(repeatedUnclosed.c_str(), static_cast<PCWSTR>(result));
    }
    {
        std::wstring repeatedWithClose = repeatedUnclosed + L"}";
        const std::wstring expectedWithClose = repeatedUnclosed.substr(0, repeatedUnclosed.size() - 2) + L"0";
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(EnumerateItems));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(repeatedWithClose.c_str()));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
        Assert::AreEqual(expectedWithClose.c_str(), static_cast<PCWSTR>(result));
    }
}

TEST_METHOD (VerifyLiteralBracesAroundRandomizerUuid)
{
    CComPtr<IPowerRenameRegEx> engine;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
    Assert::AreEqual(S_OK, engine->PutFlags(RandomizeItems | UseRegularExpressions));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"{${ruuidv4}}"));
    unsigned long index = 0;
    CComHeapPtr<wchar_t> result;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
    const std::wstring output(static_cast<PCWSTR>(result));
    Assert::AreEqual(size_t{ 38 }, output.size());
    Assert::AreEqual(L'{', output.front());
    Assert::AreEqual(L'}', output.back());
    Assert::IsTrue(output.find(L"ruuidv4") == std::wstring::npos);
}

TEST_METHOD (VerifyEscapedDollarsWithCountersDatesMetadataAndCaptures)
{
    const struct
    {
        DWORD flags;
        PCWSTR search;
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        { EnumerateItems, L"file", L"$${}", L"${}" },
        { EnumerateItems | UseRegularExpressions, L"(file)", L"$${}", L"${}" },
        { EnumerateItems, L"file", L"$$${}", L"$0" },
        { EnumerateItems | UseRegularExpressions, L"(file)", L"$$${}", L"$0" },
        { EnumerateItems, L"file", L"$$$${}", L"$${}" },
        { EnumerateItems, L"file", L"$${padding=3}", L"${padding=3}" },
        { EnumerateItems | UseRegularExpressions, L"(file)", L"$${padding=3}", L"${padding=3}" },
        { EnumerateItems, L"file", L"$$${padding=3}", L"$000" },
        { EnumerateItems | UseRegularExpressions, L"(file)", L"$$${padding=3}", L"$000" },
        { RandomizeItems, L"file", L"$${rstringdigit=3}", L"${rstringdigit=3}" },
        { EnumerateItems | UseRegularExpressions, L"(file)", L"$1${}", L"file0" },
        { 0, L"file", L"$$YYYY_$$$YYYY", L"$YYYY_$2026" },
        { 0, L"file", L"$$CAMERA_MAKE_$$$CAMERA_MAKE", L"$CAMERA_MAKE_$Canon" },
        { UseRegularExpressions, L"(file)", L"$$YYYY_$$$YYYY_$$CAMERA_MAKE_$$$CAMERA_MAKE", L"$YYYY_$2026_$CAMERA_MAKE_$Canon" },
        { EnumerateItems, L"file", L"$DATE_TAKEN_YYYY_$HEIGHT_$DESCRIPTION_$DOCUMENT_ID", L"$DATE_TAKEN_YYYY_$HEIGHT_$DESCRIPTION_$DOCUMENT_ID" },
        { UseRegularExpressions, L"(file)", L"$${}", L"${}" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(test.flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(test.search));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        if (std::wstring_view(test.replacement).find(L"CAMERA_MAKE") != std::wstring_view::npos)
        {
            Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"Canon" } }));
        }
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyGeneratedTextIsNotReplacementSyntax)
{
    for (const DWORD flags : { DWORD{ EnumerateItems }, DWORD{ EnumerateItems | UseRegularExpressions } })
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm((flags & UseRegularExpressions) ? L"(file)" : L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"$CAMERA_MAKE_$$${}"));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"$YYYY-${}-$1" } }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
        Assert::AreEqual(L"$YYYY-${}-$1_$0", static_cast<PCWSTR>(result));
        Assert::AreEqual(1UL, index);
    }

    CComPtr<IPowerRenameRegEx> engine;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
    Assert::AreEqual(S_OK, engine->PutFlags(EnumerateItems | UseRegularExpressions));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"(file)"));
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"$CAMERA_MAKE_$1"));
    Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"a\\b(c)$&$0$1${}" } }));
    unsigned long index = 0;
    CComHeapPtr<wchar_t> result;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
    Assert::AreEqual(L"a\\b(c)$&$0$1${}_file", static_cast<PCWSTR>(result));
    Assert::AreEqual(1UL, index);
}

TEST_METHOD (VerifyRegexFlagToggleRefreshesTokenParsingAndGetReplaceTermPreservesRaw)
{
    CComPtr<IPowerRenameRegEx> engine;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
    Assert::AreEqual(S_OK, engine->PutFlags(0));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"$1_${padding=3}"));

    CComHeapPtr<wchar_t> rawReplace;
    Assert::AreEqual(S_OK, engine->GetReplaceTerm(&rawReplace));
    Assert::AreEqual(L"$1_${padding=3}", static_cast<PCWSTR>(rawReplace));

    unsigned long index = 0;
    CComHeapPtr<wchar_t> plainResult;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &plainResult, index));
    Assert::AreEqual(L"$1_${padding=3}", static_cast<PCWSTR>(plainResult));

    Assert::AreEqual(S_OK, engine->PutFlags(UseRegularExpressions | EnumerateItems));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"(file)"));
    rawReplace.Free();
    Assert::AreEqual(S_OK, engine->GetReplaceTerm(&rawReplace));
    Assert::AreEqual(L"$1_${padding=3}", static_cast<PCWSTR>(rawReplace));

    index = 0;
    CComHeapPtr<wchar_t> regexResult;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &regexResult, index));
    Assert::AreEqual(L"file_000", static_cast<PCWSTR>(regexResult));
}

TEST_METHOD (VerifyUnicodeAndCombiningMarksWithTokens)
{
    const struct
    {
        DWORD flags;
        PCWSTR search;
        PCWSTR source;
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        // macOS-style NFD "résumé" (e + U+0301 -> NFC U+00E9) with date and counter.
        { EnumerateItems | UseRegularExpressions, L"^(.*)$", L"resume", L"re\u0301sume\u0301_$YYYY_${}", L"r\u00E9sum\u00E9_2026_0" },

        // Devanagari "फोटो" ("photo"), which uses non-precomposable combining vowel signs, with date and counter.
        { EnumerateItems | UseRegularExpressions, L"^(.*)$", L"IMG_0001", L"\u092B\u094B\u091F\u094B_$YYYY_${}", L"\u092B\u094B\u091F\u094B_2026_0" },

        // Camera emoji (supplementary-plane surrogate pair U+1F4F8) in a photo rename pattern.
        { EnumerateItems | UseRegularExpressions, L"^(.*)$", L"IMG_0001", L"trip_\U0001F4F8_$YYYY_${}", L"trip_\U0001F4F8_2026_0" },

        // NFD "café" with a split metadata token that must not re-join into $CAMERA_MAKE.
        { EnumerateItems | UseRegularExpressions, L"^(.*)$", L"cafe\u0301", L"cafe\u0301_$CAMERA_${}MAKE", L"caf\u00E9_$CAMERA_0MAKE" },

        // NFD "café" with a nested counter expression that stays literal.
        { EnumerateItems | UseRegularExpressions, L"^(.*)$", L"cafe\u0301", L"cafe\u0301_${start=1${padding=3}}_${}", L"caf\u00E9_${start=1${padding=3}}_0" },

        // Realistic metadata value containing combining mark, emoji, and token-like text stays verbatim.
        { EnumerateItems | UseRegularExpressions, L"^(.*)$", L"IMG_0001", L"$CAMERA_MAKE_$1", L"\u092B\u094B\u091F\u094B_\U0001F4F8_$1$YYYY${}_IMG_0001" },
        { EnumerateItems, L"IMG_0001", L"IMG_0001", L"$CAMERA_MAKE_${}", L"\u092B\u094B\u091F\u094B_\U0001F4F8_$1$YYYY${}_0" },

        // Arabic-Indic digit (U+0663, '٣') in padding is ignored safely by ASCII option parsing.
        { EnumerateItems, L"IMG_0001", L"IMG_0001", L"cafe\u0301_${padding=\u0663}", L"caf\u00E9_0" },
    };

    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(test.flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(test.search));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"\u092B\u094B\u091F\u094B_\U0001F4F8_$1$YYYY${}" } }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(test.source, &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyTenPlusCaptureGroups)
{
    const struct
    {
        DWORD flags;
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        // Boost resolves $010/$012 as groups 10/12; std preserves PR #5116's 1-digit ($1-$9) contract.
        { UseRegularExpressions, L"$10", UseBoostLib ? L"j" : L"a0" },
        { UseRegularExpressions, L"$12", UseBoostLib ? L"l" : L"a2" },
        { UseRegularExpressions | EnumerateItems, L"$12${}", UseBoostLib ? L"l0" : L"a20" },
        { UseRegularExpressions, L"$1$YYYY", L"a2026" },
        { UseRegularExpressions | EnumerateItems, L"$1${}", L"a0" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(test.flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"(a)(b)(c)(d)(e)(f)(g)(h)(i)(j)(k)(l)"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"abcdefghijkl", &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyRandomizeOnlyBraceInteractionsAndToggle)
{
    const struct
    {
        DWORD flags;
        PCWSTR search;
        PCWSTR source;
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        { RandomizeItems, L"file", L"file", L"$${foo}", L"${foo}" },
        { RandomizeItems, L"file", L"file", L"${foo}", L"${foo}" },
        { RandomizeItems, L"file", L"file", L"${$YYYY}", L"${2026}" },
        { RandomizeItems | UseRegularExpressions, L"(file)", L"file", L"$${foo}", L"${foo}" },
        { RandomizeItems | UseRegularExpressions, L"(file)", L"file", L"${$YYYY}", L"${2026}" },
        { RandomizeItems | UseRegularExpressions, L"(file)", L"file", L"$${1}", L"${1}" },
        { RandomizeItems | UseRegularExpressions, L"(file)", L"file", L"${1}", UseBoostLib ? L"file" : L"${1}" },
        { UseRegularExpressions, L"(file)", L"file", L"${0}", L"${0}" },
        { UseRegularExpressions, L"(file)", L"file", L"${01}", UseBoostLib ? L"file" : L"${01}" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(test.flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(test.search));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(test.source, &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }

    Assert::IsTrue(isFileTimeUsed(L"${$YYYY}", RandomizeItems));
    Assert::IsFalse(isFileTimeUsed(L"${$YYYY}", EnumerateItems));

    // Verify toggling RandomizeItems refreshes parsed tokens.
    CComPtr<IPowerRenameRegEx> engine;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
    Assert::AreEqual(S_OK, engine->PutFlags(0));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"id_${rstringdigit=3}"));
    unsigned long index = 0;
    CComHeapPtr<wchar_t> offResult;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &offResult, index));
    Assert::AreEqual(L"id_${rstringdigit=3}", static_cast<PCWSTR>(offResult));
    Assert::AreEqual(S_OK, engine->PutFlags(RandomizeItems));
    CComHeapPtr<wchar_t> onResult;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &onResult, index));
    Assert::AreEqual(size_t{ 6 }, wcslen(static_cast<PCWSTR>(onResult)));
    Assert::IsTrue(std::wstring_view(static_cast<PCWSTR>(onResult)).starts_with(L"id_"));
}

TEST_METHOD (VerifyOversizedAndMalformedNumericOptionsDoNotThrow)
{
    const struct
    {
        DWORD flags;
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        // Overflowing integers and non-numeric values are ignored safely without throwing.
        { RandomizeItems, L"id_${rstringalnum=999999999999999}", L"id_${rstringalnum=999999999999999}" },
        { RandomizeItems, L"id_${rstringdigit=abc}", L"id_${rstringdigit=abc}" },
        { EnumerateItems, L"id_${padding=999999999999999}", L"id_0" },
        { EnumerateItems | RandomizeItems, L"id_${rstringalnum=999999999999999}", L"id_0" },
    };

    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(test.flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyCapturedSpecialCharsAndMatchAllWithCounters)
{
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(UseRegularExpressions | EnumerateItems));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"pre(a\\$1b\\\\c)post"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"$1_${}_$&_$`_$'_$YYYY"));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"Xprea$1b\\cpostY", &result, index));
        Assert::AreEqual(L"Xa$1b\\c_0_prea$1b\\cpost_X_Y_2026Y", static_cast<PCWSTR>(result));
        Assert::AreEqual(1UL, index);
    }

    for (const DWORD flags : { DWORD{ MatchAllOccurrences | EnumerateItems }, DWORD{ MatchAllOccurrences | EnumerateItems | UseRegularExpressions } })
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"a"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"$YYYY_${}"));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"aba", &result, index));
        Assert::AreEqual(L"2026_0b2026_0", static_cast<PCWSTR>(result));
        Assert::AreEqual(1UL, index);
    }
}

TEST_METHOD (VerifyDateMetadataAndCountersTogether)
{
    const SYSTEMTIME time{ 2026, 12, 0, 15, 11, 54, 54, 0 };
    const PowerRenameLib::MetadataPatternMap patterns{ { L"CAMERA_MAKE", L"X" } };
    const struct
    {
        PCWSTR replacement;
        PCWSTR first;
        PCWSTR second;
    } cases[] = {
        { L"$YYYY-$MM-$DD_${}", L"2026-12-15_0", L"2026-12-15_1" },
        { L"$YYYY-$MM-$DD_${padding=3}", L"2026-12-15_000", L"2026-12-15_001" },
        { L"${padding=3}_$YYYY-$MM-$DD", L"000_2026-12-15", L"001_2026-12-15" },
        { L"${}_$YYYY_${start=10,increment=2}_$MM", L"0_2026_10_12", L"1_2026_12_12" },
        { L"$CAMERA_MAKE_${}_$YYYY_${padding=3}", L"X_0_2026_000", L"X_1_2026_001" },
        { L"${}${}_$YYYY", L"00_2026", L"11_2026" },
        { L"$CAMERA_MAKE${}", L"X0", L"X1" },
        { L"$YYYY$1_${}", L"2026file_0", L"2026file_1" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(UseRegularExpressions | EnumerateItems));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"^(file)$"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(time));
        Assert::AreEqual(S_OK, engine->PutMetadataPatterns(patterns));
        unsigned long index = 0;
        for (const auto expected : { test.first, test.second })
        {
            CComHeapPtr<wchar_t> result;
            Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
            Assert::AreEqual(expected, static_cast<PCWSTR>(result), test.replacement);
        }
        CComHeapPtr<wchar_t> unchanged;
        Assert::AreEqual(S_OK, engine->Replace(L"other", &unchanged, index), test.replacement);
        Assert::AreEqual(L"other", static_cast<PCWSTR>(unchanged), test.replacement);
        Assert::AreEqual(2UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyCountersWithDateWithoutMetadata)
{
    for (const DWORD flags : { DWORD{ EnumerateItems }, DWORD{ EnumerateItems | UseRegularExpressions } })
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"${}_$YYYY-${padding=3}"));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
        Assert::AreEqual(L"0_2026-000", static_cast<PCWSTR>(result));
        Assert::AreEqual(1UL, index);
    }
}

TEST_METHOD (VerifyPrivateUseAndTokenLikeMetadataArePreserved)
{
    CComPtr<IPowerRenameRegEx> engine;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
    Assert::AreEqual(S_OK, engine->PutFlags(EnumerateItems));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"\uE000_$CAMERA_MAKE_${}_$YYYY"));
    Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
    Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"\uE001${padding=3}" } }));
    unsigned long index = 0;
    CComHeapPtr<wchar_t> result;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
    Assert::AreEqual(L"\uE000_\uE001${padding=3}_0_2026", static_cast<PCWSTR>(result));
    Assert::AreEqual(1UL, index);
}

TEST_METHOD (VerifyCounterBoundariesInMetadataExpressions)
{
    const struct
    {
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        { L"${}$CAMERA_MAKE${}", L"0Camera0" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(EnumerateItems));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"Camera" } }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyCountersSurroundExpandingMetadata)
{
    CComPtr<IPowerRenameRegEx> engine;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
    Assert::AreEqual(S_OK, engine->PutFlags(UseRegularExpressions | EnumerateItems));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(L"${}_$CAMERA_MAKE_${padding=3}"));
    Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"LongCameraManufacturer" } }));
    unsigned long index = 0;
    CComHeapPtr<wchar_t> result;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
    Assert::AreEqual(L"0_LongCameraManufacturer_000", static_cast<PCWSTR>(result));
    Assert::AreEqual(1UL, index);
}

TEST_METHOD (VerifyDateExpansionBufferBoundary)
{
    CComPtr<IPowerRenameRegEx> engine;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
    Assert::AreEqual(S_OK, engine->PutFlags(EnumerateItems));
    Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
    Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
    unsigned long index = 0;
    std::wstring replacement(255, L'a');
    replacement += L"$YYYY${}";
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(replacement.c_str()));
    CComHeapPtr<wchar_t> result;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index));
    const std::wstring expected = std::wstring(255, L'a') + L"20260";
    Assert::AreEqual(expected.c_str(), static_cast<PCWSTR>(result));
    Assert::AreEqual(1UL, index);

    replacement.insert(0, 1, L'a');
    Assert::AreEqual(S_OK, engine->PutReplaceTerm(replacement.c_str()));
    CComHeapPtr<wchar_t> longer;
    Assert::AreEqual(S_OK, engine->Replace(L"file", &longer, index));
    const std::wstring expectedLonger = std::wstring(256, L'a') + L"20261";
    Assert::AreEqual(expectedLonger.c_str(), static_cast<PCWSTR>(longer));
    Assert::AreEqual(2UL, index);
}

TEST_METHOD (VerifyDateExpansionPreservesDollarAndCounterParsing)
{
    const struct
    {
        PCWSTR replacement;
        PCWSTR expected;
    } cases[] = {
        { L"literal_$unknown_${}_$YYYY", L"literal_$unknown_0_2026" },
        { L"${}_${}_$YYYY", L"0_0_2026" },
        { L"$YYYY_${incomplete", L"2026_${incomplete" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(EnumerateItems));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
        Assert::AreEqual(test.expected, static_cast<PCWSTR>(result), test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyDateMetadataAndRandomizersTogether)
{
    const struct
    {
        DWORD flags;
        PCWSTR replacement;
        PCWSTR prefix;
        PCWSTR suffix;
    } cases[] = {
        { RandomizeItems, L"$YYYY_${rstringdigit=2}_$CAMERA_MAKE", L"2026_", L"_X" },
        { EnumerateItems | RandomizeItems, L"${rstringdigit=2}_$YYYY_${padding=3}_$CAMERA_MAKE_${start=10}", L"", L"_2026_000_X_10" },
        { EnumerateItems | RandomizeItems, L"${padding=3}_$CAMERA_MAKE_${rstringdigit=2}_$YYYY", L"000_X_", L"_2026" },
        { EnumerateItems | RandomizeItems, L"$YYYY_${rstringdigit=0}${}_${rstringdigit=2}", L"2026_0_", L"" },
    };
    for (const auto& test : cases)
    {
        CComPtr<IPowerRenameRegEx> engine;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &engine));
        Assert::AreEqual(S_OK, engine->PutFlags(test.flags));
        Assert::AreEqual(S_OK, engine->PutSearchTerm(L"file"));
        Assert::AreEqual(S_OK, engine->PutReplaceTerm(test.replacement));
        Assert::AreEqual(S_OK, engine->PutFileTime(SYSTEMTIME{ 2026, 12, 0, 15, 11, 0, 0, 0 }));
        Assert::AreEqual(S_OK, engine->PutMetadataPatterns({ { L"CAMERA_MAKE", L"X" } }));
        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, engine->Replace(L"file", &result, index), test.replacement);
        const std::wstring output(static_cast<PCWSTR>(result));
        const std::wstring prefix(test.prefix);
        const std::wstring suffix(test.suffix);
        Assert::AreEqual(prefix.size() + 2 + suffix.size(), output.size(), test.replacement);
        Assert::IsTrue(output.starts_with(prefix), test.replacement);
        Assert::IsTrue(output.ends_with(suffix), test.replacement);
        Assert::IsTrue(output[prefix.size()] >= L'0' && output[prefix.size()] <= L'9', test.replacement);
        Assert::IsTrue(output[prefix.size() + 1] >= L'0' && output[prefix.size() + 1] <= L'9', test.replacement);
        Assert::AreEqual(1UL, index, test.replacement);
    }
}

TEST_METHOD (VerifyCombinedEnumerationAndRandomization)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(EnumerateItems | RandomizeItems));
    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"orig"));
    Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(L"item_${start=10,increment=2,padding=4}_${rstringdigit=2}"));
    const struct
    {
        PCWSTR prefix;
        unsigned long expectedIndex;
    } cases[] = {
        { L"item_0010_", 1 },
        { L"item_0012_", 2 },
    };
    unsigned long index = 0;
    for (const auto& testCase : cases)
    {
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig", &result, index));
        Assert::IsNotNull(static_cast<PCWSTR>(result));
        const std::wstring output(static_cast<PCWSTR>(result));
        Assert::AreEqual(size_t{ 12 }, output.length());
        Assert::IsTrue(output.compare(0, 10, testCase.prefix) == 0);
        Assert::IsTrue(output[10] >= L'0' && output[10] <= L'9');
        Assert::IsTrue(output[11] >= L'0' && output[11] <= L'9');
        Assert::IsTrue(output.find(L"${") == std::wstring::npos);
        Assert::AreEqual(testCase.expectedIndex, index);
    }
}

TEST_METHOD (VerifySuppliedTimeTokensResetBetweenItems)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(0));
    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"orig.txt"));
    Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(L"$YYYY_$MM_$DD__$hh-$mm-$ss_$fff.txt"));
    const struct
    {
        SYSTEMTIME time;
        PCWSTR expected;
    } cases[] = {
        { { 2026, 7, 0, 2, 11, 54, 54, 123 }, L"2026_07_02__11-54-54_123.txt" },
        { { 2025, 12, 0, 3, 9, 8, 7, 6 }, L"2025_12_03__09-08-07_006.txt" },
    };
    for (const auto& testCase : cases)
    {
        Assert::AreEqual(S_OK, renameRegEx->PutFileTime(testCase.time));
        CComHeapPtr<wchar_t> result;
        unsigned long index = 0;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig.txt", &result, index));
        Assert::AreEqual(testCase.expected, static_cast<PCWSTR>(result));
        Assert::AreEqual(1UL, index);

        Assert::AreEqual(S_OK, renameRegEx->ResetFileTime());
        CComHeapPtr<wchar_t> resetResult;
        index = 0;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig.txt", &resetResult, index));
        Assert::AreEqual(L"$YYYY_$MM_$DD__$hh-$mm-$ss_$fff.txt", static_cast<PCWSTR>(resetResult));
        Assert::AreEqual(1UL, index);

        Assert::AreEqual(S_OK, renameRegEx->PutFileTime(testCase.time));
        CComHeapPtr<wchar_t> reappliedResult;
        index = 0;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig.txt", &reappliedResult, index));
        Assert::AreEqual(testCase.expected, static_cast<PCWSTR>(reappliedResult));
        Assert::AreEqual(1UL, index);
    }
}

TEST_METHOD (VerifySuppliedMetadataResetAndReactivation)
{
    const PowerRenameLib::MetadataPatternMap patterns{ { L"CAMERA_MAKE", L"Canon" } };
    for (const DWORD flags : { DWORD{ 0 }, DWORD{ UseRegularExpressions } })
    {
        CComPtr<IPowerRenameRegEx> renameRegEx;
        Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
        Assert::AreEqual(S_OK, renameRegEx->PutFlags(flags));
        Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"orig.txt"));
        Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(L"$CAMERA_MAKE.txt"));
        Assert::AreEqual(S_OK, renameRegEx->PutMetadataPatterns(patterns));

        unsigned long index = 0;
        CComHeapPtr<wchar_t> result;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig.txt", &result, index));
        Assert::AreEqual(L"Canon.txt", static_cast<PCWSTR>(result));
        Assert::AreEqual(1UL, index);

        Assert::AreEqual(S_OK, renameRegEx->ResetMetadata());
        CComHeapPtr<wchar_t> resetResult;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig.txt", &resetResult, index));
        Assert::AreEqual(L"$CAMERA_MAKE.txt", static_cast<PCWSTR>(resetResult));
        Assert::AreEqual(2UL, index);

        Assert::AreEqual(S_OK, renameRegEx->PutMetadataPatterns(patterns));
        CComHeapPtr<wchar_t> reappliedResult;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig.txt", &reappliedResult, index));
        Assert::AreEqual(L"Canon.txt", static_cast<PCWSTR>(reappliedResult));
        Assert::AreEqual(3UL, index);

        Assert::AreEqual(S_OK, renameRegEx->PutMetadataPatterns({}));
        CComHeapPtr<wchar_t> emptyMapResult;
        Assert::AreEqual(S_OK, renameRegEx->Replace(L"orig.txt", &emptyMapResult, index));
        Assert::AreEqual(L"$CAMERA_MAKE.txt", static_cast<PCWSTR>(emptyMapResult));
        Assert::AreEqual(4UL, index);
    }
}

TEST_METHOD (VerifyReplaceFirstWildCardUseRegex)
{
    SearchReplaceExpected sreTable[] = {
        //search, replace, test, result
        { L".*", L"Foo", L"AAAAAA", L"Foo" },
    };
    VerifyReplaceFirstWildcard(sreTable, ARRAYSIZE(sreTable), UseRegularExpressions);
}

TEST_METHOD (VerifyReplaceFirstWildCardMatchAllOccurrences)
{
    SearchReplaceExpected sreTable[] = {
        //search, replace, test, result
        { L".*", L"Foo", L"AAAAAA", L"AAAAAA" },
        { L".*", L"Foo", L".*", L"Foo" },
        { L".*", L"Foo", L".*Bar.*", L"FooBarFoo" },
    };
    VerifyReplaceFirstWildcard(sreTable, ARRAYSIZE(sreTable), MatchAllOccurrences);
}

TEST_METHOD (VerifyReplaceFirstWildNoFlags)
{
    SearchReplaceExpected sreTable[] = {
        //search, replace, test, result
        { L".*", L"Foo", L"AAAAAA", L"AAAAAA" },
        { L".*", L"Foo", L".*", L"Foo" },
    };
    VerifyReplaceFirstWildcard(sreTable, ARRAYSIZE(sreTable), 0);
}

TEST_METHOD (VerifyEventsFire)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    CMockPowerRenameRegExEvents* mockEvents = new CMockPowerRenameRegExEvents();
    CComPtr<IPowerRenameRegExEvents> regExEvents;
    Assert::IsTrue(mockEvents->QueryInterface(IID_PPV_ARGS(&regExEvents)) == S_OK);
    DWORD cookie = 0;
    Assert::IsTrue(renameRegEx->Advise(regExEvents, &cookie) == S_OK);
    DWORD flags = MatchAllOccurrences | UseRegularExpressions | CaseSensitive;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"FOO") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"BAR") == S_OK);
    Assert::IsTrue(renameRegEx->PutFileTime(SYSTEMTIME{ 0 }) == S_OK);
    Assert::IsTrue(renameRegEx->ResetFileTime() == S_OK);
    Assert::IsTrue(lstrcmpi(L"FOO", mockEvents->m_searchTerm) == 0);
    Assert::IsTrue(lstrcmpi(L"BAR", mockEvents->m_replaceTerm) == 0);
    Assert::IsTrue(flags == mockEvents->m_flags);
    Assert::IsTrue(renameRegEx->UnAdvise(cookie) == S_OK);
    mockEvents->Release();
}

TEST_METHOD (VerifyUnsubscribedObserverStaysUnchangedAndCanSubscribeAgain)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    CComPtr<CMockPowerRenameRegExEvents> mockEvents;
    mockEvents.Attach(new CMockPowerRenameRegExEvents());
    DWORD cookie = 0;
    Assert::AreEqual(S_OK, renameRegEx->Advise(mockEvents, &cookie));
    const HRESULT firstSearchHr = renameRegEx->PutSearchTerm(L"first");
    const HRESULT firstReplaceHr = renameRegEx->PutReplaceTerm(L"one");
    const HRESULT firstFlagsHr = renameRegEx->PutFlags(CaseSensitive);
    const HRESULT firstUnadviseHr = renameRegEx->UnAdvise(cookie);
    Assert::AreEqual(S_OK, firstUnadviseHr);
    Assert::AreEqual(S_OK, firstSearchHr);
    Assert::AreEqual(S_OK, firstReplaceHr);
    Assert::AreEqual(S_OK, firstFlagsHr);
    Assert::AreEqual(L"first", mockEvents->m_searchTerm);
    Assert::AreEqual(L"one", mockEvents->m_replaceTerm);
    Assert::AreEqual(DWORD{ CaseSensitive }, mockEvents->m_flags);

    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"second"));
    Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(L"two"));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(MatchAllOccurrences));
    CComHeapPtr<wchar_t> searchTerm;
    CComHeapPtr<wchar_t> replaceTerm;
    DWORD flags = 0;
    Assert::AreEqual(S_OK, renameRegEx->GetSearchTerm(&searchTerm));
    Assert::AreEqual(S_OK, renameRegEx->GetReplaceTerm(&replaceTerm));
    Assert::AreEqual(S_OK, renameRegEx->GetFlags(&flags));
    Assert::AreEqual(L"second", static_cast<PCWSTR>(searchTerm));
    Assert::AreEqual(L"two", static_cast<PCWSTR>(replaceTerm));
    Assert::AreEqual(DWORD{ MatchAllOccurrences }, flags);
    Assert::AreEqual(L"first", mockEvents->m_searchTerm);
    Assert::AreEqual(L"one", mockEvents->m_replaceTerm);
    Assert::AreEqual(DWORD{ CaseSensitive }, mockEvents->m_flags);

    Assert::AreEqual(S_OK, renameRegEx->Advise(mockEvents, &cookie));
    const DWORD combinedFlags = CaseSensitive | MatchAllOccurrences;
    const HRESULT thirdSearchHr = renameRegEx->PutSearchTerm(L"third");
    const HRESULT thirdReplaceHr = renameRegEx->PutReplaceTerm(L"three");
    const HRESULT thirdFlagsHr = renameRegEx->PutFlags(combinedFlags);
    const HRESULT thirdUnadviseHr = renameRegEx->UnAdvise(cookie);
    Assert::AreEqual(S_OK, thirdUnadviseHr);
    Assert::AreEqual(S_OK, thirdSearchHr);
    Assert::AreEqual(S_OK, thirdReplaceHr);
    Assert::AreEqual(S_OK, thirdFlagsHr);
    Assert::AreEqual(L"third", mockEvents->m_searchTerm);
    Assert::AreEqual(L"three", mockEvents->m_replaceTerm);
    Assert::AreEqual(combinedFlags, mockEvents->m_flags);
}

TEST_METHOD (VerifyObserverCookiesOnlyRemoveTheirOwnActiveSubscription)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    const HRESULT createHr = CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx);
    Assert::AreEqual(S_OK, createHr);
    const HRESULT flagsHr = renameRegEx->PutFlags(0);
    Assert::AreEqual(S_OK, flagsHr);
    CComPtr<CMockPowerRenameRegExEvents> firstObserver;
    firstObserver.Attach(new CMockPowerRenameRegExEvents());
    CComPtr<CMockPowerRenameRegExEvents> secondObserver;
    secondObserver.Attach(new CMockPowerRenameRegExEvents());
    DWORD firstCookie = 0;
    DWORD secondCookie = 0;
    DWORD renewedCookie = 0;
    const HRESULT firstAdviseHr = renameRegEx->Advise(firstObserver, &firstCookie);
    const HRESULT secondAdviseHr = renameRegEx->Advise(secondObserver, &secondCookie);
    const HRESULT initialSearchHr = renameRegEx->PutSearchTerm(L"initial");
    const DWORD initialFirstCount = firstObserver->m_searchTermChangedCount;
    const DWORD initialSecondCount = secondObserver->m_searchTermChangedCount;
    const HRESULT firstUnadviseHr = renameRegEx->UnAdvise(firstCookie);
    const HRESULT remainingSearchHr = renameRegEx->PutSearchTerm(L"remaining");
    const DWORD remainingFirstCount = firstObserver->m_searchTermChangedCount;
    const DWORD remainingSecondCount = secondObserver->m_searchTermChangedCount;
    const HRESULT renewedAdviseHr = renameRegEx->Advise(firstObserver, &renewedCookie);
    const HRESULT staleUnadviseHr = renameRegEx->UnAdvise(firstCookie);
    const HRESULT restoredSearchHr = renameRegEx->PutSearchTerm(L"restored");
    const DWORD restoredFirstCount = firstObserver->m_searchTermChangedCount;
    const DWORD restoredSecondCount = secondObserver->m_searchTermChangedCount;
    const HRESULT renewedUnadviseHr = renameRegEx->UnAdvise(renewedCookie);
    const HRESULT secondUnadviseHr = renameRegEx->UnAdvise(secondCookie);

    Assert::AreEqual(S_OK, firstAdviseHr);
    Assert::AreEqual(S_OK, secondAdviseHr);
    Assert::AreEqual(S_OK, initialSearchHr);
    Assert::AreEqual(S_OK, firstUnadviseHr);
    Assert::AreEqual(S_OK, remainingSearchHr);
    Assert::AreEqual(S_OK, renewedAdviseHr);
    Assert::AreEqual(E_FAIL, staleUnadviseHr);
    Assert::AreEqual(S_OK, restoredSearchHr);
    Assert::AreEqual(S_OK, renewedUnadviseHr);
    Assert::AreEqual(S_OK, secondUnadviseHr);
    Assert::AreEqual(DWORD{ 1 }, initialFirstCount);
    Assert::AreEqual(DWORD{ 1 }, initialSecondCount);
    Assert::AreEqual(DWORD{ 1 }, remainingFirstCount);
    Assert::AreEqual(DWORD{ 2 }, remainingSecondCount);
    Assert::AreEqual(DWORD{ 2 }, restoredFirstCount);
    Assert::AreEqual(DWORD{ 3 }, restoredSecondCount);
    Assert::AreEqual(L"restored", firstObserver->m_searchTerm);
    Assert::AreEqual(L"restored", secondObserver->m_searchTerm);
}

TEST_METHOD (VerifyUnchangedTermsNotifyOnlyWhenRenamingIsForced)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(0));
    CComPtr<CMockPowerRenameRegExEvents> mockEvents;
    mockEvents.Attach(new CMockPowerRenameRegExEvents());
    DWORD cookie = 0;
    Assert::AreEqual(S_OK, renameRegEx->Advise(mockEvents, &cookie));

    HRESULT setterResults[8] = {};
    DWORD searchCounts[8] = {};
    DWORD replaceCounts[8] = {};
    setterResults[0] = renameRegEx->PutSearchTerm(L"search", false);
    searchCounts[0] = mockEvents->m_searchTermChangedCount;
    replaceCounts[0] = mockEvents->m_replaceTermChangedCount;
    setterResults[1] = renameRegEx->PutReplaceTerm(L"replace", false);
    searchCounts[1] = mockEvents->m_searchTermChangedCount;
    replaceCounts[1] = mockEvents->m_replaceTermChangedCount;
    setterResults[2] = renameRegEx->PutSearchTerm(L"search", false);
    searchCounts[2] = mockEvents->m_searchTermChangedCount;
    replaceCounts[2] = mockEvents->m_replaceTermChangedCount;
    setterResults[3] = renameRegEx->PutReplaceTerm(L"replace", false);
    searchCounts[3] = mockEvents->m_searchTermChangedCount;
    replaceCounts[3] = mockEvents->m_replaceTermChangedCount;
    setterResults[4] = renameRegEx->PutSearchTerm(L"search", true);
    searchCounts[4] = mockEvents->m_searchTermChangedCount;
    replaceCounts[4] = mockEvents->m_replaceTermChangedCount;
    setterResults[5] = renameRegEx->PutReplaceTerm(L"replace", true);
    searchCounts[5] = mockEvents->m_searchTermChangedCount;
    replaceCounts[5] = mockEvents->m_replaceTermChangedCount;
    setterResults[6] = renameRegEx->PutSearchTerm(L"search", false);
    searchCounts[6] = mockEvents->m_searchTermChangedCount;
    replaceCounts[6] = mockEvents->m_replaceTermChangedCount;
    setterResults[7] = renameRegEx->PutReplaceTerm(L"replace", false);
    searchCounts[7] = mockEvents->m_searchTermChangedCount;
    replaceCounts[7] = mockEvents->m_replaceTermChangedCount;
    const HRESULT unadviseHr = renameRegEx->UnAdvise(cookie);

    Assert::AreEqual(S_OK, unadviseHr);
    const DWORD expectedCounts[8][2] = {
        { 1, 0 },
        { 1, 1 },
        { 1, 1 },
        { 1, 1 },
        { 2, 1 },
        { 2, 2 },
        { 2, 2 },
        { 2, 2 }
    };
    for (size_t index = 0; index < ARRAYSIZE(setterResults); ++index)
    {
        Assert::AreEqual(S_OK, setterResults[index]);
        Assert::AreEqual(expectedCounts[index][0], searchCounts[index]);
        Assert::AreEqual(expectedCounts[index][1], replaceCounts[index]);
    }
    Assert::AreEqual(L"search", mockEvents->m_searchTerm);
    Assert::AreEqual(L"replace", mockEvents->m_replaceTerm);
}

TEST_METHOD (VerifyEnumerationTemplateChangesNotifyOnlyWhenChangedOrForced)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(EnumerateItems));
    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"orig"));
    CComPtr<CMockPowerRenameRegExEvents> mockEvents;
    mockEvents.Attach(new CMockPowerRenameRegExEvents());
    CComHeapPtr<wchar_t> firstOutput;
    CComHeapPtr<wchar_t> changedOutput;
    unsigned long firstIndex = 0;
    unsigned long changedIndex = 0;
    DWORD cookie = 0;
    const HRESULT adviseHr = renameRegEx->Advise(mockEvents, &cookie);

    HRESULT setterResults[6] = {};
    DWORD searchCounts[6] = {};
    DWORD replaceCounts[6] = {};
    setterResults[0] = renameRegEx->PutReplaceTerm(L"item_${start=10}", false);
    searchCounts[0] = mockEvents->m_searchTermChangedCount;
    replaceCounts[0] = mockEvents->m_replaceTermChangedCount;
    const HRESULT firstReplaceHr = renameRegEx->Replace(L"orig", &firstOutput, firstIndex);
    const DWORD firstOutputSearchCount = mockEvents->m_searchTermChangedCount;
    const DWORD firstOutputReplaceCount = mockEvents->m_replaceTermChangedCount;
    setterResults[1] = renameRegEx->PutReplaceTerm(L"item_${start=10}", false);
    searchCounts[1] = mockEvents->m_searchTermChangedCount;
    replaceCounts[1] = mockEvents->m_replaceTermChangedCount;
    setterResults[2] = renameRegEx->PutReplaceTerm(L"item_${start=10}", true);
    searchCounts[2] = mockEvents->m_searchTermChangedCount;
    replaceCounts[2] = mockEvents->m_replaceTermChangedCount;
    setterResults[3] = renameRegEx->PutReplaceTerm(L"item_${start=10}", false);
    searchCounts[3] = mockEvents->m_searchTermChangedCount;
    replaceCounts[3] = mockEvents->m_replaceTermChangedCount;
    setterResults[4] = renameRegEx->PutReplaceTerm(L"item_${start=20}", false);
    searchCounts[4] = mockEvents->m_searchTermChangedCount;
    replaceCounts[4] = mockEvents->m_replaceTermChangedCount;
    const HRESULT changedReplaceHr = renameRegEx->Replace(L"orig", &changedOutput, changedIndex);
    const DWORD changedOutputSearchCount = mockEvents->m_searchTermChangedCount;
    const DWORD changedOutputReplaceCount = mockEvents->m_replaceTermChangedCount;
    setterResults[5] = renameRegEx->PutReplaceTerm(L"item_${start=20}", false);
    searchCounts[5] = mockEvents->m_searchTermChangedCount;
    replaceCounts[5] = mockEvents->m_replaceTermChangedCount;
    const HRESULT unadviseHr = renameRegEx->UnAdvise(cookie);
    const DWORD finalSearchCount = mockEvents->m_searchTermChangedCount;
    const DWORD finalReplaceCount = mockEvents->m_replaceTermChangedCount;

    Assert::AreEqual(S_OK, adviseHr);
    Assert::AreEqual(S_OK, unadviseHr);
    const DWORD expectedReplaceCounts[6] = { 1, 1, 2, 2, 3, 3 };
    for (size_t index = 0; index < ARRAYSIZE(setterResults); ++index)
    {
        Assert::AreEqual(S_OK, setterResults[index]);
        Assert::AreEqual(DWORD{ 0 }, searchCounts[index]);
        Assert::AreEqual(expectedReplaceCounts[index], replaceCounts[index]);
    }
    Assert::AreEqual(S_OK, firstReplaceHr);
    Assert::IsNotNull(static_cast<PCWSTR>(firstOutput));
    Assert::AreEqual(L"item_10", static_cast<PCWSTR>(firstOutput));
    Assert::AreEqual(1UL, firstIndex);
    Assert::AreEqual(DWORD{ 0 }, firstOutputSearchCount);
    Assert::AreEqual(DWORD{ 1 }, firstOutputReplaceCount);
    Assert::AreEqual(S_OK, changedReplaceHr);
    Assert::IsNotNull(static_cast<PCWSTR>(changedOutput));
    Assert::AreEqual(L"item_20", static_cast<PCWSTR>(changedOutput));
    Assert::AreEqual(1UL, changedIndex);
    Assert::AreEqual(DWORD{ 0 }, changedOutputSearchCount);
    Assert::AreEqual(DWORD{ 3 }, changedOutputReplaceCount);
    Assert::AreEqual(DWORD{ 0 }, finalSearchCount);
    Assert::AreEqual(DWORD{ 3 }, finalReplaceCount);
}

TEST_METHOD (VerifyRepeatedClearsNotifyForSearchButNotForReplacement)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(0));
    CComPtr<CMockPowerRenameRegExEvents> mockEvents;
    mockEvents.Attach(new CMockPowerRenameRegExEvents());
    CComHeapPtr<wchar_t> firstSearch;
    CComHeapPtr<wchar_t> repeatedSearch;
    CComHeapPtr<wchar_t> firstReplace;
    CComHeapPtr<wchar_t> repeatedReplace;
    DWORD cookie = 0;
    const HRESULT adviseHr = renameRegEx->Advise(mockEvents, &cookie);

    HRESULT setterResults[6] = {};
    DWORD searchCounts[6] = {};
    DWORD replaceCounts[6] = {};
    HRESULT getterResults[4] = {};
    DWORD getterSearchCounts[4] = {};
    DWORD getterReplaceCounts[4] = {};
    setterResults[0] = renameRegEx->PutSearchTerm(L"search", false);
    searchCounts[0] = mockEvents->m_searchTermChangedCount;
    replaceCounts[0] = mockEvents->m_replaceTermChangedCount;
    setterResults[1] = renameRegEx->PutReplaceTerm(L"replace", false);
    searchCounts[1] = mockEvents->m_searchTermChangedCount;
    replaceCounts[1] = mockEvents->m_replaceTermChangedCount;
    setterResults[2] = renameRegEx->PutSearchTerm(L"", false);
    searchCounts[2] = mockEvents->m_searchTermChangedCount;
    replaceCounts[2] = mockEvents->m_replaceTermChangedCount;
    const bool firstSearchPayloadIsNull = mockEvents->m_searchTerm == nullptr;
    getterResults[0] = renameRegEx->GetSearchTerm(&firstSearch);
    getterSearchCounts[0] = mockEvents->m_searchTermChangedCount;
    getterReplaceCounts[0] = mockEvents->m_replaceTermChangedCount;
    setterResults[3] = renameRegEx->PutSearchTerm(L"", false);
    searchCounts[3] = mockEvents->m_searchTermChangedCount;
    replaceCounts[3] = mockEvents->m_replaceTermChangedCount;
    const bool repeatedSearchPayloadIsNull = mockEvents->m_searchTerm == nullptr;
    getterResults[1] = renameRegEx->GetSearchTerm(&repeatedSearch);
    getterSearchCounts[1] = mockEvents->m_searchTermChangedCount;
    getterReplaceCounts[1] = mockEvents->m_replaceTermChangedCount;
    setterResults[4] = renameRegEx->PutReplaceTerm(L"", false);
    searchCounts[4] = mockEvents->m_searchTermChangedCount;
    replaceCounts[4] = mockEvents->m_replaceTermChangedCount;
    const bool firstReplacePayloadIsEmpty = mockEvents->m_replaceTerm != nullptr && mockEvents->m_replaceTerm[0] == L'\0';
    getterResults[2] = renameRegEx->GetReplaceTerm(&firstReplace);
    getterSearchCounts[2] = mockEvents->m_searchTermChangedCount;
    getterReplaceCounts[2] = mockEvents->m_replaceTermChangedCount;
    setterResults[5] = renameRegEx->PutReplaceTerm(L"", false);
    searchCounts[5] = mockEvents->m_searchTermChangedCount;
    replaceCounts[5] = mockEvents->m_replaceTermChangedCount;
    const bool repeatedReplacePayloadIsEmpty = mockEvents->m_replaceTerm != nullptr && mockEvents->m_replaceTerm[0] == L'\0';
    getterResults[3] = renameRegEx->GetReplaceTerm(&repeatedReplace);
    getterSearchCounts[3] = mockEvents->m_searchTermChangedCount;
    getterReplaceCounts[3] = mockEvents->m_replaceTermChangedCount;
    const HRESULT unadviseHr = renameRegEx->UnAdvise(cookie);
    const DWORD finalSearchCount = mockEvents->m_searchTermChangedCount;
    const DWORD finalReplaceCount = mockEvents->m_replaceTermChangedCount;

    Assert::AreEqual(S_OK, adviseHr);
    Assert::AreEqual(S_OK, unadviseHr);
    const DWORD expectedSetterCounts[6][2] = {
        { 1, 0 },
        { 1, 1 },
        { 2, 1 },
        { 3, 1 },
        { 3, 2 },
        { 3, 2 }
    };
    for (size_t index = 0; index < ARRAYSIZE(setterResults); ++index)
    {
        Assert::AreEqual(S_OK, setterResults[index]);
        Assert::AreEqual(expectedSetterCounts[index][0], searchCounts[index]);
        Assert::AreEqual(expectedSetterCounts[index][1], replaceCounts[index]);
    }
    const DWORD expectedGetterCounts[4][2] = {
        { 2, 1 },
        { 3, 1 },
        { 3, 2 },
        { 3, 2 }
    };
    for (size_t index = 0; index < ARRAYSIZE(getterResults); ++index)
    {
        Assert::AreEqual(S_OK, getterResults[index]);
        Assert::AreEqual(expectedGetterCounts[index][0], getterSearchCounts[index]);
        Assert::AreEqual(expectedGetterCounts[index][1], getterReplaceCounts[index]);
    }
    Assert::AreEqual(DWORD{ 3 }, finalSearchCount);
    Assert::AreEqual(DWORD{ 2 }, finalReplaceCount);
    Assert::IsTrue(firstSearch == nullptr);
    Assert::IsTrue(repeatedSearch == nullptr);
    Assert::IsTrue(firstReplace != nullptr);
    Assert::IsTrue(repeatedReplace != nullptr);
    Assert::AreEqual(L"", static_cast<PCWSTR>(firstReplace));
    Assert::AreEqual(L"", static_cast<PCWSTR>(repeatedReplace));
    Assert::IsTrue(firstSearchPayloadIsNull);
    Assert::IsTrue(repeatedSearchPayloadIsNull);
    Assert::IsTrue(firstReplacePayloadIsEmpty);
    Assert::IsTrue(repeatedReplacePayloadIsEmpty);
}

TEST_METHOD (VerifyTermGetterCopiesAreIndependentOfStoredTerms)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::AreEqual(S_OK, CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx));
    Assert::AreEqual(S_OK, renameRegEx->PutFlags(0));
    Assert::AreEqual(S_OK, renameRegEx->PutSearchTerm(L"search"));
    Assert::AreEqual(S_OK, renameRegEx->PutReplaceTerm(L"replace"));

    CComHeapPtr<wchar_t> firstSearch;
    CComHeapPtr<wchar_t> firstReplace;
    Assert::AreEqual(S_OK, renameRegEx->GetSearchTerm(&firstSearch));
    Assert::AreEqual(S_OK, renameRegEx->GetReplaceTerm(&firstReplace));
    Assert::IsTrue(firstSearch != nullptr);
    Assert::IsTrue(firstReplace != nullptr);
    Assert::AreEqual(L"search", static_cast<PCWSTR>(firstSearch));
    Assert::AreEqual(L"replace", static_cast<PCWSTR>(firstReplace));
    firstSearch[0] = L'X';
    firstReplace[0] = L'Y';

    CComHeapPtr<wchar_t> secondSearch;
    CComHeapPtr<wchar_t> secondReplace;
    Assert::AreEqual(S_OK, renameRegEx->GetSearchTerm(&secondSearch));
    Assert::AreEqual(S_OK, renameRegEx->GetReplaceTerm(&secondReplace));
    Assert::IsTrue(secondSearch != nullptr);
    Assert::IsTrue(secondReplace != nullptr);
    Assert::AreEqual(L"search", static_cast<PCWSTR>(secondSearch));
    Assert::AreEqual(L"replace", static_cast<PCWSTR>(secondReplace));

    firstSearch.Free();
    firstReplace.Free();
    Assert::AreEqual(L"search", static_cast<PCWSTR>(secondSearch));
    Assert::AreEqual(L"replace", static_cast<PCWSTR>(secondReplace));
    CComHeapPtr<wchar_t> thirdSearch;
    CComHeapPtr<wchar_t> thirdReplace;
    Assert::AreEqual(S_OK, renameRegEx->GetSearchTerm(&thirdSearch));
    Assert::AreEqual(S_OK, renameRegEx->GetReplaceTerm(&thirdReplace));
    Assert::IsTrue(thirdSearch != nullptr);
    Assert::IsTrue(thirdReplace != nullptr);
    Assert::AreEqual(L"search", static_cast<PCWSTR>(thirdSearch));
    Assert::AreEqual(L"replace", static_cast<PCWSTR>(thirdReplace));
}

TEST_METHOD (VerifySimpleCounterNoRegex)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foo$1bar_0", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifySimpleCounterNoEnum)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_${}", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifySimpleCounter)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"bar_${}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_0", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyMultipleCounters)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"_${}_bar_${}") == S_OK);
    unsigned long index = {};
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foo_0_bar_0", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyCounterIncrementCustomization)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"bar_${increment=10}") == S_OK);
    unsigned long index = 1;
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_10", result);
    Assert::AreEqual<unsigned long>(index, 2);
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_20", result);
    Assert::AreEqual<unsigned long>(index, 3);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyCounterStartCustomization)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"bar_${start=1000}") == S_OK);
    unsigned long index = 5;
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_1005", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyCounterPaddingCustomization)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"bar_${padding=5}") == S_OK);
    unsigned long index = 204;
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_00204", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyCounterAllCustomizations)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"bar_${increment=7,start=993,padding=5}") == S_OK);
    unsigned long index = 12;
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_01077", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerDefaultFlags)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = 0;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${rstringalnum=9}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foo$1bar_${rstringalnum=9}", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerNoRegex)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = RandomizeItems;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foo$1bar_${}", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerNoRandomizerRegEx)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${rstringalnum=9}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_${rstringalnum=9}", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerRegEx)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = RandomizeItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${rstringalnum=9}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    std::wstring resultStr(result);
    std::wregex pattern(L"foobar_\\w{9}");
    Assert::IsTrue(std::regex_match(resultStr, pattern));
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerRegExZeroValue)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = RandomizeItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${rstringalnum=0}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    Assert::AreEqual(L"foobar_", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerRegExChar)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = RandomizeItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${rstringalpha=9}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    std::wstring resultStr(result);
    std::wregex pattern(L"foobar_[A-Za-z]{9}");
    Assert::IsTrue(std::regex_match(resultStr, pattern));
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerRegExNum)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = RandomizeItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${rstringdigit=9}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    std::wstring resultStr(result);
    std::wregex pattern(L"foobar_\\d{9}");
    Assert::IsTrue(std::regex_match(resultStr, pattern));
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerRegExUuid)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = RandomizeItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${ruuidv4}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    std::wstring resultStr(result);
    std::wregex pattern(L"foobar_[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-4[0-9a-fA-F]{3}-[89aAbB][0-9a-fA-F]{3}-[0-9a-fA-F]{12}");
    Assert::IsTrue(std::regex_match(resultStr, pattern));
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyRandomizerRegExAllBackToBack)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = RandomizeItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);
    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"bar") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"$1bar_${rstringalnum=2}${rstringalpha=2}${rstringdigit=2}${ruuidv4}") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"foobar", &result, index) == S_OK);
    std::wstring resultStr(result);
    std::wregex pattern(L"foobar_\\w{2}[A-Za-z]{2}\\d{2}[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-4[0-9a-fA-F]{3}-[89aAbB][0-9a-fA-F]{3}-[0-9a-fA-F]{12}");
    Assert::IsTrue(std::regex_match(resultStr, pattern));
    CoTaskMemFree(result);
}

TEST_METHOD(VerifyCounterIncrementsWhenResultIsUnchanged)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = EnumerateItems | UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    renameRegEx->PutSearchTerm(L"(.*)");
    renameRegEx->PutReplaceTerm(L"NewFile-${start=1}");

    PWSTR result = nullptr;
    unsigned long index = 0;

    renameRegEx->Replace(L"DocA", &result, index);
    Assert::AreEqual(1ul, index, L"Counter should advance to 1 on first match.");
    Assert::AreEqual(L"NewFile-1", result, L"First file should be renamed correctly.");
    CoTaskMemFree(result);

    renameRegEx->Replace(L"DocB", &result, index);
    Assert::AreEqual(2ul, index, L"Counter should advance to 2 on second match.");
    Assert::AreEqual(L"NewFile-2", result, L"Second file should be renamed correctly.");
    CoTaskMemFree(result);

    // The original term and the replacement are identical.
    renameRegEx->Replace(L"NewFile-3", &result, index);
    Assert::AreEqual(3ul, index, L"Counter must advance on a match, even if the new name is identical to the old one.");
    Assert::AreEqual(L"NewFile-3", result, L"Filename should be unchanged on a coincidental match.");
    CoTaskMemFree(result);

    // Test that there wasn't a "stall" in the numbering.
    renameRegEx->Replace(L"DocC", &result, index);
    Assert::AreEqual(4ul, index, L"Counter should continue sequentially after the coincidental match.");
    Assert::AreEqual(L"NewFile-4", result, L"The subsequent file should receive the correct next number.");
    CoTaskMemFree(result);
}

// Helper function to verify normalization behavior.
void VerifyNormalizationHelper(DWORD flags)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    // 1. Unicode Normalization: NFD source with NFC search term.
    PWSTR result = nullptr;
    unsigned long index = 0;

    // Source: "Test" + U+0438 (Cyrillic small letter i) + U+0306 (combining breve).
    std::wstring sourceNFD = L"Test\u0438\u0306";
    // Search: "Test" + U+0438 (Cyrillic small letter i with breve).
    std::wstring searchNFC = L"Test\u0439";

    // A match should occur despite different normalization forms.
    Assert::IsTrue(renameRegEx->PutSearchTerm(searchNFC.c_str()) == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"Match") == S_OK);
    Assert::IsTrue(renameRegEx->Replace(sourceNFD.c_str(), &result, index) == S_OK);
    Assert::AreEqual(L"Match", result, L"Failed to match NFD source with NFC search term.");
    CoTaskMemFree(result);

    // 2. Whitespace Normalization: test non-breaking space versus regular space.
    result = nullptr;
    index = 0;

    // Source: "Hello" + non-breaking space + "World".
    std::wstring sourceNBSP = L"Hello\u00A0World";
    // Search: "Hello" + regular space + "World".
    std::wstring searchSpace = L"Hello World";

    Assert::IsTrue(renameRegEx->PutSearchTerm(searchSpace.c_str()) == S_OK);
    Assert::IsTrue(renameRegEx->Replace(sourceNBSP.c_str(), &result, index) == S_OK);
    Assert::AreEqual(L"Match", result, L"Failed to match non-breaking space source with regular space search term.");
    CoTaskMemFree(result);
}

TEST_METHOD(VerifyUnicodeAndWhitespaceNormalizationSimpleSearch)
{
    VerifyNormalizationHelper(0);
}

TEST_METHOD(VerifyUnicodeAndWhitespaceNormalizationRegex)
{
    VerifyNormalizationHelper(UseRegularExpressions);
}

TEST_METHOD(VerifyRegexMetacharacterDollarSign)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"$") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"_end") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"test.txt", &result, index) == S_OK);
    Assert::AreEqual(L"test.txt_end", result);
    CoTaskMemFree(result);
}

TEST_METHOD(VerifyRegexMetacharacterCaret)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);
    DWORD flags = UseRegularExpressions;
    Assert::IsTrue(renameRegEx->PutFlags(flags) == S_OK);

    PWSTR result = nullptr;
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"^") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"start_") == S_OK);
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"test.txt", &result, index) == S_OK);
    Assert::AreEqual(L"start_test.txt", result);
    CoTaskMemFree(result);
}

TEST_METHOD (VerifyTermChangeBetweenLinguisticallyEqualTerms)
{
    CComPtr<IPowerRenameRegEx> renameRegEx;
    Assert::IsTrue(CPowerRenameRegEx::s_CreateInstance(UseBoostLib, &renameRegEx) == S_OK);

    // "ss" and "ß" compare equal linguistically, so changing one into the other must still be applied.
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"ss") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"\u00DF") == S_OK);
    Assert::IsTrue(renameRegEx->PutSearchTerm(L"\u00DF") == S_OK);
    Assert::IsTrue(renameRegEx->PutReplaceTerm(L"ss") == S_OK);

    PWSTR result = nullptr;
    unsigned long index = {};
    Assert::IsTrue(renameRegEx->Replace(L"Ma\u00DF", &result, index) == S_OK);
    Assert::AreEqual(L"Mass", result);
    CoTaskMemFree(result);
}

#ifndef TESTS_PARTIAL
};
}
#endif
