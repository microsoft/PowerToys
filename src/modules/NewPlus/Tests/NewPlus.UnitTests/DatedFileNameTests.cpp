#include "pch.h"
#include "Helpers.h"
#include <CppUnitTest.h>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace NewPlusUnitTests
{
    namespace
    {
        std::wstring FormatExpectedLocaleDatePart(const SYSTEMTIME& st, PCWSTR format)
        {
            wchar_t localeName[LOCALE_NAME_MAX_LENGTH]{};
            if (GetUserDefaultLocaleName(localeName, LOCALE_NAME_MAX_LENGTH) == 0)
            {
                StringCchCopyW(localeName, LOCALE_NAME_MAX_LENGTH, L"en-US");
            }

            wchar_t buf[MAX_PATH]{};
            GetDateFormatEx(localeName, 0, &st, format, buf, ARRAYSIZE(buf), nullptr);
            wchar_t upper = L'\0';
            if (buf[0] != L'\0' && LCMapStringEx(localeName, LCMAP_UPPERCASE, buf, 1, &upper, 1, nullptr, nullptr, 0) == 1)
            {
                buf[0] = upper;
            }
            return buf;
        }

        SYSTEMTIME MakeTestTime(WORD year, WORD month, WORD day, WORD hour, WORD minute, WORD second, WORD ms)
        {
            SYSTEMTIME st{};
            st.wYear = year;
            st.wMonth = month;
            st.wDay = day;
            st.wHour = hour;
            st.wMinute = minute;
            st.wSecond = second;
            st.wMilliseconds = ms;

            // Compute accurate wDayOfWeek via FileTime roundtrip for GetDateFormatEx.
            FILETIME ft{};
            if (SystemTimeToFileTime(&st, &ft))
            {
                SYSTEMTIME normalized{};
                if (FileTimeToSystemTime(&ft, &normalized))
                {
                    st.wDayOfWeek = normalized.wDayOfWeek;
                }
            }
            return st;
        }

        std::wstring RunDated(PCWSTR pattern, const SYSTEMTIME& st)
        {
            wchar_t out[MAX_PATH]{};
            const HRESULT hr = GetDatedFileName(out, ARRAYSIZE(out), pattern, st);
            Assert::IsTrue(SUCCEEDED(hr));
            return out;
        }
    }

    TEST_CLASS(DatedFileNameTests)
    {
    public:
        TEST_METHOD(NullAndEmptyInputReturnInvalidArg)
        {
            const SYSTEMTIME st = MakeTestTime(2026, 4, 7, 15, 5, 9, 87);
            wchar_t out[MAX_PATH] = L"untouched";

            Assert::AreEqual(E_INVALIDARG, GetDatedFileName(out, ARRAYSIZE(out), nullptr, st));
            Assert::AreEqual(E_INVALIDARG, GetDatedFileName(out, ARRAYSIZE(out), L"", st));
        }

        TEST_METHOD(NoDollarFastPathCopiesVerbatim)
        {
            const SYSTEMTIME st = MakeTestTime(2026, 4, 7, 15, 5, 9, 87);
            Assert::AreEqual(std::wstring(L"Report_2026.txt"), RunDated(L"Report_2026.txt", st));
            Assert::AreEqual(std::wstring(L"01. Normal Template (v2).docx"), RunDated(L"01. Normal Template (v2).docx", st));
        }

        TEST_METHOD(AllYearMonthDayNumericTokens)
        {
            const SYSTEMTIME st = MakeTestTime(2026, 4, 7, 15, 5, 9, 87);
            Assert::AreEqual(std::wstring(L"2026-26-6"), RunDated(L"$YYYY-$YY-$Y", st));
            Assert::AreEqual(std::wstring(L"04-4-07-7"), RunDated(L"$MM-$M-$DD-$D", st));
        }

        TEST_METHOD(LocaleMonthAndDayNameTokens)
        {
            const SYSTEMTIME st = MakeTestTime(2026, 4, 7, 15, 5, 9, 87);
            const std::wstring expected =
                FormatExpectedLocaleDatePart(st, L"MMMM") + L"|" +
                FormatExpectedLocaleDatePart(st, L"MMM") + L"|" +
                FormatExpectedLocaleDatePart(st, L"dddd") + L"|" +
                FormatExpectedLocaleDatePart(st, L"ddd");

            Assert::AreEqual(expected, RunDated(L"$MMMM|$MMM|$DDDD|$DDD", st));
        }

        TEST_METHOD(AllTimeAndMillisecondTokensAcrossAmPmBoundaries)
        {
            // Midnight: hour12=12, AM/am, hour24=00/0
            const SYSTEMTIME midnight = MakeTestTime(2026, 1, 2, 0, 4, 7, 5);
            Assert::AreEqual(std::wstring(L"12-12-AM-am-00-0-04-4-07-7-005-00-0"),
                             RunDated(L"$HH-$H-$TT-$tt-$hh-$h-$mm-$m-$ss-$s-$fff-$ff-$f", midnight));

            // Morning: hour12=05/5, AM/am, hour24=05/5
            const SYSTEMTIME morning = MakeTestTime(2026, 1, 2, 5, 19, 38, 89);
            Assert::AreEqual(std::wstring(L"05-5-AM-am-05-5-19-19-38-38-089-08-0"),
                             RunDated(L"$HH-$H-$TT-$tt-$hh-$h-$mm-$m-$ss-$s-$fff-$ff-$f", morning));

            // Noon: hour12=12, PM/pm, hour24=12
            const SYSTEMTIME noon = MakeTestTime(2026, 1, 2, 12, 0, 0, 789);
            Assert::AreEqual(std::wstring(L"12-12-PM-pm-12-12-00-0-00-0-789-78-7"),
                             RunDated(L"$HH-$H-$TT-$tt-$hh-$h-$mm-$m-$ss-$s-$fff-$ff-$f", noon));

            // Afternoon: hour12=03/3, PM/pm, hour24=15
            const SYSTEMTIME afternoon = MakeTestTime(2026, 1, 2, 15, 45, 59, 432);
            Assert::AreEqual(std::wstring(L"03-3-PM-pm-15-15-45-45-59-59-432-43-4"),
                             RunDated(L"$HH-$H-$TT-$tt-$hh-$h-$mm-$m-$ss-$s-$fff-$ff-$f", afternoon));
        }

        TEST_METHOD(LongestTokenMatchingAndAdjacentTokens)
        {
            const SYSTEMTIME st = MakeTestTime(2026, 4, 7, 15, 5, 9, 432);
            Assert::AreEqual(std::wstring(L"file_26Y"), RunDated(L"file_$YYY", st));
            Assert::AreEqual(std::wstring(L"file_03H"), RunDated(L"file_$HHH", st));
            Assert::AreEqual(std::wstring(L"file_07T"), RunDated(L"file_$DDT", st));
            Assert::AreEqual(std::wstring(L"20260407_150509_432"), RunDated(L"$YYYY$MM$DD_$hh$mm$ss_$fff", st));
            Assert::AreEqual(std::wstring(L"20266"), RunDated(L"$YYYY$Y", st));
            Assert::AreEqual(FormatExpectedLocaleDatePart(st, L"MMMM") + L"M", RunDated(L"$MMMMM", st));
        }

        TEST_METHOD(DollarEscapingAndUnknownTokens)
        {
            const SYSTEMTIME st = MakeTestTime(2026, 4, 7, 15, 5, 9, 87);
            Assert::AreEqual(std::wstring(L"$$YYYY"), RunDated(L"$$YYYY", st));
            Assert::AreEqual(std::wstring(L"$$2026"), RunDated(L"$$$YYYY", st));
            Assert::AreEqual(std::wstring(L"$$$$YYYY"), RunDated(L"$$$$YYYY", st));
            Assert::AreEqual(std::wstring(L"$$$$2026"), RunDated(L"$$$$$YYYY", st));
            Assert::AreEqual(std::wstring(L"prefix_2026_$$YYYY_$$2026_$$$$YYYY"),
                             RunDated(L"prefix_$YYYY_$$YYYY_$$$YYYY_$$$$YYYY", st));

            // Unknown tokens and single $T/$t/$PARENT_FOLDER_NAME must pass through unchanged
            Assert::AreEqual(std::wstring(L"$PARENT_FOLDER_NAME"), RunDated(L"$PARENT_FOLDER_NAME", st));
            Assert::AreEqual(std::wstring(L"$T_$t_$UNKNOWN_$$$UNKNOWN"), RunDated(L"$T_$t_$UNKNOWN_$$$UNKNOWN", st));
            Assert::AreEqual(std::wstring(L"end$"), RunDated(L"end$", st));
            Assert::AreEqual(std::wstring(L"end$$"), RunDated(L"end$$", st));
            Assert::AreEqual(std::wstring(L"end$$$"), RunDated(L"end$$$", st));
        }
    };
}
