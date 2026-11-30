// PowerRename native fuzz entry point: exercise source interpretation,
// replacement token parsing, and rename helper boundaries with arbitrary input.

#include <algorithm>
#include <array>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <cstdlib>
#include <cwchar>
#include <string>
#include <string_view>
#include <vector>

#include <PowerRenameRegEx.h>
#include <Randomizer.h>
#include <Enumerating.h>
#include <Helpers.h>
#include <Win32FilenameRules.h>
#include <RenameBatchPlanner.h>
#include <RenameDependencyGraph.h>
#include <SecureRandomStrings.h>
#include <RenamePreviewExport.h>
#include <RenameChildPath.h>
#include <RenamePlanDiagnostics.h>
#include <RenameConflictSuggestions.h>
#include <RenamePreviewSnapshot.h>
#include <RenameOutcomeJournal.h>
#include <RenameStagingPlanner.h>
#include <RenameOutcomeCsvReader.h>

namespace
{
    constexpr size_t MaxFuzzStringLength = 2048;

    // Copy UTF-16 code units rather than interpreting arbitrary fuzzer byte
    // offsets as wchar_t pointers. The old reinterpret_cast could dereference
    // an unaligned pointer when an input segment had an odd byte length.
    std::wstring DecodeWide(const uint8_t* bytes, size_t byteCount)
    {
        static_assert(sizeof(wchar_t) == 2, "PowerRename fuzzing requires Windows UTF-16 wchar_t");
        const size_t count = std::min(byteCount / sizeof(wchar_t), MaxFuzzStringLength);
        std::wstring result(count, L'\0');
        if (count != 0)
        {
            std::memcpy(result.data(), bytes, count * sizeof(wchar_t));
        }

        return result;
    }

    void FailInvariant()
    {
        // Assert is disabled in release builds, including release fuzz targets.
        std::abort();
    }

    void ValidateRandomTokens(const std::wstring& input)
    {
        const auto options = parseRandomizerOptions(input);
        size_t lastEnd = 0;
        for (const auto& option : options)
        {
            const auto span = option.replaceStrSpan;
            if (!option.isValid() ||
                span.offset < lastEnd ||
                span.length < 4 ||
                span.offset > input.size() ||
                span.length > input.size() - span.offset)
            {
                FailInvariant();
            }

            const std::wstring token = input.substr(span.offset, span.length);
            if (!token.starts_with(L"${") || !token.ends_with(L'}'))
            {
                FailInvariant();
            }

            if (option.length && (*option.length <= 0 || *option.length > 255))
            {
                FailInvariant();
            }

            lastEnd = span.offset + span.length;
        }
    }

    void FuzzTrimming(const std::wstring& input)
    {
        // Include a terminator even if the input contains embedded NULs.
        const size_t visibleSize = wcslen(input.c_str());
        std::vector<wchar_t> output(visibleSize + 1, L'\0');
        const HRESULT hr = GetTrimmedFileName(output.data(),
                                              static_cast<UINT>(output.size()),
                                              input.c_str());
        if (FAILED(hr))
        {
            FailInvariant();
        }

        const std::wstring trimmed(output.data());
        if (trimmed.size() > visibleSize)
        {
            FailInvariant();
        }

        // A trim operation must never introduce new characters: output must
        // always be a contiguous range of the original visible input.
        if (std::wstring_view(input.data(), visibleSize).find(trimmed) == std::wstring::npos)
        {
            FailInvariant();
        }
    }

    void FuzzRandomGeneration(const std::wstring& replacement)
    {
        const auto options = parseRandomizerOptions(replacement);
        for (const auto& option : options)
        {
            const auto generated = Randomizer(option).randomize();
            const size_t expected = option.length ? static_cast<size_t>(*option.length) : size_t{ 36 };
            if (generated.size() != expected)
            {
                FailInvariant();
            }

            const bool digitOnly = option.digit.value_or(false);
            const bool alphabeticOnly = option.alpha.value_or(false);
            if (digitOnly && !std::all_of(generated.begin(), generated.end(), [](char c) {
                    return c >= '0' && c <= '9';
                }))
            {
                FailInvariant();
            }

            if (alphabeticOnly && !std::all_of(generated.begin(), generated.end(), [](char c) {
                    return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
                }))
            {
                FailInvariant();
            }
        }
    }

    void FuzzEnumeration(const std::wstring& replacement, uint8_t seed)
    {
        const auto parsed = parseEnumOptions(replacement);
        size_t previousEnd = 0;
        const unsigned long index = static_cast<unsigned long>(seed) * 1048576UL;

        for (const auto& option : parsed)
        {
            const EnumSpan span = option.replaceStrSpan;
            if (span.offset < previousEnd ||
                span.length < 3 ||
                span.offset > replacement.size() ||
                span.length > replacement.size() - span.offset)
            {
                FailInvariant();
            }

            const std::wstring_view source(replacement.data() + span.offset, span.length);
            if (!source.starts_with(L"${") || !source.ends_with(L'}'))
            {
                FailInvariant();
            }

            Enumerator counter(option);
            std::array<wchar_t, 32> text{};
            const size_t written = counter.printTo(text.data(), text.size(), index);
            if (written >= text.size() ||
                (written != 0 && wcslen(text.data()) != written))
            {
                FailInvariant();
            }

            // All formatted counter values are signed decimal numbers with
            // optional leading zeroes. No other character should be emitted.
            for (size_t i = 0; i < written; ++i)
            {
                const wchar_t value = text[i];
                if ((value < L'0' || value > L'9') && (i != 0 || value != L'-'))
                {
                    FailInvariant();
                }
            }

            previousEnd = span.offset + span.length;
        }
    }

    void FuzzWin32LeafRules(const std::wstring& candidate, uint8_t seed)
    {
        const size_t visibleSize = wcslen(candidate.c_str());
        const std::wstring_view leaf(candidate.data(), visibleSize);
        const size_t componentLimit = seed == 0 ? 0 : size_t{ 1 } + seed;
        const auto checked = PowerRenameLib::FilenameRules::ValidateLeaf(leaf, componentLimit);

        if (checked.offset > leaf.size() ||
            checked.valid() != (checked.problem == PowerRenameLib::FilenameRules::Problem::None))
        {
            FailInvariant();
        }

        if (checked.valid())
        {
            for (wchar_t ch : leaf)
            {
                if (ch < 32 || PowerRenameLib::FilenameRules::ForbiddenCharacter(ch))
                {
                    FailInvariant();
                }
            }

            if (leaf.empty() ||
                leaf.back() == L' ' || leaf.back() == L'.' ||
                PowerRenameLib::FilenameRules::IsReservedDeviceName(leaf) ||
                (componentLimit != 0 && leaf.size() > componentLimit))
            {
                FailInvariant();
            }
        }

        // Applying a larger component limit must never introduce an error.
        if (componentLimit != 0 && checked.valid())
        {
            if (!PowerRenameLib::FilenameRules::ValidateLeaf(leaf, componentLimit + 1).valid())
            {
                FailInvariant();
            }
        }
    }

    void FuzzBatchPlanner(const std::wstring& source,
                          const std::wstring& replacement,
                          const std::wstring& additional,
                          uint8_t seed)
    {
        using namespace PowerRenameLib::BatchPlanning;
        std::array<Candidate, 4> candidates{
            Candidate{ L"C:\\batch\\a_" + source, replacement, true },
            Candidate{ L"C:\\batch\\b_" + additional, replacement, true },
            Candidate{ L"C:\\other\\c_" + source, additional, true },
            Candidate{ L"C:\\batch\\untouched_" + additional, L"", false },
        };

        // Path comparisons operate only on strings; no fuzzer input is ever
        // passed to the filesystem or to IFileOperation.
        const auto result = Analyze(candidates);
        const auto dependency = AnalyzeDependencies(result);
        for (size_t index : dependency.directExecutionOrder)
        {
            if (index >= candidates.size())
            {
                FailInvariant();
            }
        }
        for (const auto& cycle : dependency.cycles)
        {
            if (cycle.size() < 2)
            {
                FailInvariant();
            }
            for (size_t index : cycle)
            {
                if (index >= candidates.size())
                {
                    FailInvariant();
                }
            }
        }

        if (result.items.size() != candidates.size() ||
            result.readyCount + result.duplicateCount + result.conflictCount > candidates.size())
        {
            FailInvariant();
        }

        for (size_t i = 0; i < result.items.size(); ++i)
        {
            const auto& item = result.items[i];
            if (item.relatedIndex != static_cast<size_t>(-1) &&
                item.relatedIndex >= candidates.size())
            {
                FailInvariant();
            }

            if (item.CanQueue() && item.destinationKey.empty())
            {
                FailInvariant();
            }
        }

        if ((seed & 1) && !result.items.empty())
        {
            // Replaying the same planning input must be deterministic even
            // though unordered_map iteration order is not specified.
            const auto replay = Analyze(candidates);
            for (size_t i = 0; i < candidates.size(); ++i)
            {
                if (result.items[i].reason != replay.items[i].reason)
                {
                    FailInvariant();
                }
            }
        }
    }

    class FuzzEntropy final : public PowerRenameLib::RandomStrings::EntropySource
    {
    public:
        explicit FuzzEntropy(std::wstring_view input) : input(input) {}

        bool Fill(std::span<uint8_t> output) override
        {
            if (input.empty())
            {
                return false;
            }

            for (uint8_t& byte : output)
            {
                byte = static_cast<uint8_t>(input[position++ % input.size()]);
            }
            return true;
        }

    private:
        std::wstring_view input;
        size_t position = 0;
    };

    void FuzzSecureRandomMapping(const std::wstring& input, uint8_t seed)
    {
        constexpr std::string_view characters =
            "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        const size_t alphabetLength = 1 + (seed % characters.size());
        const size_t requestedLength = 1 + (seed % PowerRenameLib::RandomStrings::MaxTokenLength);
        const std::string_view alphabet = characters.substr(0, alphabetLength);
        FuzzEntropy entropy(input);
        std::string result = "unchanged";
        const bool succeeded = PowerRenameLib::RandomStrings::GenerateWithEntropy(
            alphabet, requestedLength, entropy, result);
        if (succeeded)
        {
            if (result.size() != requestedLength ||
                !std::all_of(result.begin(), result.end(), [&](char ch) {
                    return alphabet.find(ch) != std::string_view::npos;
                }))
            {
                FailInvariant();
            }
        }
        else if (result != "unchanged")
        {
            FailInvariant();
        }
    }

    void FuzzPreviewExport(const std::wstring& source,
                           const std::wstring& replacement,
                           const std::wstring& additional,
                           uint8_t flags)
    {
        using namespace PowerRenameLib::PreviewExport;
        std::array<Row, 3> rows{
            Row{ source, replacement, Status::Ready, false, true },
            Row{ additional, source, Status::InvalidName, true, false },
            Row{ replacement, additional, Status::Unchanged, false, true },
        };
        Options options;
        options.format = (flags & 1) ? Format::Json : Format::Csv;
        options.maxBytes = 2048 + flags * 128;
        options.protectSpreadsheetFormulas = (flags & 2) != 0;

        std::string output = "previous";
        const bool ok = Serialize(rows, output, options);
        if (ok)
        {
            if (output.size() > options.maxBytes || output == "previous")
            {
                FailInvariant();
            }
            // Repeat the exact serialization to detect nondeterminism.
            std::string replay;
            if (!Serialize(rows, replay, options) || replay != output)
            {
                FailInvariant();
            }
        }
        else if (output != "previous")
        {
            FailInvariant();
        }
    }

    void FuzzChildRebase(const std::wstring& source,
                         const std::wstring& destination,
                         uint8_t seed)
    {
        using namespace PowerRenameLib::ChildPaths;
        const std::wstring oldPath = L"C:\\before\\" + source;
        const std::wstring nextParent = L"C:\\after\\" + destination;
        const auto prefix = size_t{ 9 } + (seed % 2);
        std::wstring rebased = L"sentinel";
        const auto state = TryRebase(oldPath, prefix, nextParent, rebased,
                                     260 + seed);
        if (state == RebaseResult::Rebased)
        {
            if (rebased.empty() || rebased == oldPath || rebased.size() > 260 + seed)
            {
                FailInvariant();
            }
        }
        else if (rebased != L"sentinel")
        {
            FailInvariant();
        }
    }

    void FuzzPlanDiagnostics(const std::wstring& source,
                             const std::wstring& proposed,
                             const std::wstring& other,
                             uint8_t flags)
    {
        using namespace PowerRenameLib::BatchPlanning;
        using namespace PowerRenameLib::PlanningDiagnostics;
        std::array<Candidate, 3> candidates{
            Candidate{ L"C:\\data\\" + source, proposed, (flags & 1) != 0 },
            Candidate{ L"C:\\data\\" + other, proposed, (flags & 2) != 0 },
            Candidate{ L"C:\\other\\" + source, other, (flags & 4) != 0 },
        };
        const auto batch = Analyze(candidates);
        const auto dep = AnalyzeDependencies(batch);
        const auto report = Inspect(candidates, batch, dep);
        if (report.rows.size() != candidates.size() ||
            report.summary.analyzedRows != candidates.size() ||
            report.summary.readyRows + report.summary.noChangeRows +
                report.summary.warningRows + report.summary.blockedRows != candidates.size())
        {
            FailInvariant();
        }
        for (size_t i = 0; i < report.rows.size(); ++i)
        {
            if (report.rows[i].row != i || CodeName(report.rows[i].code).empty())
            {
                FailInvariant();
            }
        }
    }

    void FuzzSuggestions(const std::wstring& input,
                         const std::wstring& replacement,
                         uint8_t seed)
    {
        using namespace PowerRenameLib::BatchPlanning;
        std::array<Candidate, 3> candidates{
            Candidate{ L"C:\\data\\a" + input, replacement, true },
            Candidate{ L"C:\\data\\b" + input, replacement, true },
            Candidate{ L"C:\\data\\held", replacement, false },
        };
        const auto analysis = Analyze(candidates);
        PowerRenameLib::ConflictSuggestions::Options opts;
        opts.maximumSuggestions = 1 + seed % 10;
        opts.maximumSuffixSearch = 1 + seed;
        const auto names = PowerRenameLib::ConflictSuggestions::Suggest(
            candidates, analysis, 0, opts);
        if (names.size() > opts.maximumSuggestions)
        {
            FailInvariant();
        }
        for (const auto& suggestion : names)
        {
            if (!suggestion.availableInPreview || suggestion.name.empty() ||
                suggestion.candidateIndex != 0 ||
                suggestion.examinedSuffixes > opts.maximumSuffixSearch)
            {
                FailInvariant();
            }
        }
    }

    void FuzzSnapshotChanges(const std::wstring& source,
                             const std::wstring& target,
                             const std::wstring& changed,
                             uint8_t flags)
    {
        using namespace PowerRenameLib::PreviewSnapshots;
        Snapshot before;
        before.items.push_back({ L"C:\\data\\" + source, target, ItemStatus::Ready, true, false });
        before.items.push_back({ L"C:\\data\\" + changed, source, ItemStatus::Ready, true, false });
        Snapshot after = before;
        after.items[0].destinationLeaf = changed;
        after.items[1].selected = (flags & 1) != 0;
        const auto comparison = Compare(before, after);
        if (comparison.changes.size() > 2 ||
            comparison.added != 0 || comparison.removed != 0 ||
            comparison.modified != comparison.changes.size())
        {
            FailInvariant();
        }
        const auto repeat = Compare(before, after);
        if (repeat.modified != comparison.modified ||
            repeat.changes.size() != comparison.changes.size())
        {
            FailInvariant();
        }
    }

    void FuzzOutcomeJournal(const std::wstring& source,
                            const std::wstring& proposed,
                            const std::wstring& observed,
                            uint8_t seed)
    {
        using namespace PowerRenameLib::OutcomeJournal;
        Journal journal(3);
        const uint64_t first = journal.Begin(0, source, proposed);
        if (first != 0)
        {
            const bool completed = (seed & 1) && !observed.empty();
            if (completed)
            {
                if (!journal.Finish(first, true, observed)) FailInvariant();
            }
            else if (seed & 2)
            {
                if (!journal.Finish(first, false, L"", seed)) FailInvariant();
            }
            else if (!journal.Cancel(first))
            {
                FailInvariant();
            }
            if (!journal.AllResolved() || journal.GetSummary().started != 1)
            {
                FailInvariant();
            }
        }
        std::string csv = "unchanged";
        const bool valid = journal.ExportCsv(csv, 1024 + seed * 32);
        if ((!valid && csv != "unchanged") || (valid && csv.empty()))
        {
            FailInvariant();
        }
    }

    void FuzzStagingPlan(const std::wstring& left,
                         const std::wstring& right,
                         uint8_t seed)
    {
        using namespace PowerRenameLib::BatchPlanning;
        std::array<Candidate, 3> candidates{
            Candidate{ L"C:\\data\\a" + left, L"b" + right, true },
            Candidate{ L"C:\\data\\b" + right, L"a" + left, true },
            Candidate{ L"C:\\data\\z", L"fresh", (seed & 1) != 0 },
        };
        const auto preview = Analyze(candidates);
        const auto deps = AnalyzeDependencies(preview);
        const auto stages = PowerRenameLib::StagingPlanner::Propose(candidates, preview, deps, seed);
        if (stages.steps.size() > candidates.size() + deps.cycles.size() ||
            stages.cyclesStaged > deps.cycles.size() ||
            stages.temporaryNamesReserved != stages.cyclesStaged)
        {
            FailInvariant();
        }
        for (const auto& step : stages.steps)
        {
            if (step.candidateIndex >= candidates.size() ||
                step.sourcePath.empty() || step.destinationPath.empty())
            {
                FailInvariant();
            }
        }
    }

    void FuzzJournalImport(const std::wstring& source,
                           const std::wstring& destination,
                           const std::wstring& observed,
                           uint8_t flags)
    {
        using namespace PowerRenameLib::OutcomeJournal;
        Journal journal;
        const auto token = journal.Begin(0, source, destination);
        if (token != 0 && (flags & 1))
        {
            if (!journal.Finish(token, !observed.empty(), observed)) FailInvariant();
        }
        std::string exported;
        if (!journal.ExportCsv(exported)) return;
        std::vector<Entry> imported;
        const auto result = ParseCsv(exported, imported);
        if (!result.ok() || imported.size() != journal.Entries().size())
        {
            FailInvariant();
        }
        if (token != 0 && imported[0].id != token)
        {
            FailInvariant();
        }
    }

    void FuzzRegexReplacement(const std::wstring& input,
                              const std::wstring& search,
                              const std::wstring& replacement,
                              uint8_t flagsSeed)
    {
        if (search.empty() || replacement.empty())
        {
            return;
        }

        CComPtr<IPowerRenameRegEx> renamer;
        if (FAILED(CPowerRenameRegEx::s_CreateInstance(&renamer)) || !renamer)
        {
            return;
        }

        DWORD flags = CaseSensitive;
        if (flagsSeed & 1)
        {
            flags |= UseRegularExpressions;
        }
        if (flagsSeed & 2)
        {
            flags |= MatchAllOccurrences;
        }
        if (flagsSeed & 4)
        {
            flags |= RandomizeItems;
        }
        if (flagsSeed & 8)
        {
            flags |= EnumerateItems;
        }

        if (FAILED(renamer->PutFlags(flags)) ||
            FAILED(renamer->PutSearchTerm(search.c_str())) ||
            FAILED(renamer->PutReplaceTerm(replacement.c_str())))
        {
            return;
        }

        PWSTR result = nullptr;
        unsigned long index = 0;
        (void)renamer->Replace(input.c_str(), &result, index);
        CoTaskMemFree(result);
    }
}

extern "C" int LLVMFuzzerTestOneInput(const uint8_t* data, size_t size)
{
    if (data == nullptr || size < 3)
    {
        return 0;
    }

    // Partition on UTF-16 code unit boundaries while preserving the entire
    // byte stream for parser and replacement fuzzing. The first two bytes
    // select a mode and flag combination.
    const uint8_t mode = data[0] % 16;
    const uint8_t flags = data[1];
    data += 2;
    size -= 2;

    const size_t firstBytes = (size / 3) & ~size_t{ 1 };
    const size_t secondBytes = ((size - firstBytes) / 2) & ~size_t{ 1 };
    const std::wstring input = DecodeWide(data, firstBytes);
    const std::wstring search = DecodeWide(data + firstBytes, secondBytes);
    const std::wstring replacement = DecodeWide(data + firstBytes + secondBytes,
                                                 size - firstBytes - secondBytes);

    switch (mode)
    {
    case 0:
        FuzzRegexReplacement(input, search, replacement, flags);
        break;
    case 1:
        ValidateRandomTokens(replacement);
        break;
    case 2:
        FuzzTrimming(input);
        break;
    case 3:
        FuzzRandomGeneration(replacement);
        break;
    case 4:
        FuzzEnumeration(replacement, flags);
        break;
    case 5:
        FuzzWin32LeafRules(input, flags);
        break;
    case 6:
        FuzzBatchPlanner(input, replacement, search, flags);
        break;
    case 7:
        FuzzSecureRandomMapping(input, flags);
        break;
    case 8:
        FuzzPreviewExport(input, search, replacement, flags);
        break;
    case 9:
        FuzzChildRebase(input, replacement, flags);
        break;
    case 10:
        FuzzPlanDiagnostics(input, search, replacement, flags);
        break;
    case 11:
        FuzzSuggestions(input, replacement, flags);
        break;
    case 12:
        FuzzSnapshotChanges(input, search, replacement, flags);
        break;
    case 13:
        FuzzOutcomeJournal(input, search, replacement, flags);
        break;
    case 14:
        FuzzStagingPlan(input, search, flags);
        break;
    case 15:
        FuzzJournalImport(input, search, replacement, flags);
        break;
    }

    return 0;
}

#ifndef DISABLE_FOR_FUZZING
int main()
{
    // Small reproducible native smoke examples. OneFuzz supplies the large
    // corpus and fuzz iterations in release configurations.
    const std::vector<std::vector<uint8_t>> examples = {
        { 0, 0, 'f', 0, 'o', 0, 'o', 0, 'b', 0, 'a', 0, 'r', 0 },
        { 1, 0, '$', 0, '{', 0, 'r', 0, 'u', 0, 'u', 0, 'i', 0, 'd', 0, 'v', 0, '4', 0, '}', 0 },
        { 2, 0, ' ', 0, ' ', 0, 'x', 0, '.', 0 },
        { 3, 0, 'x', 0, 'y', 0, 'z', 0, '$', 0, '{', 0, 'r', 0, 's', 0, 't', 0 },
        { 4, 0, '$', 0, '{', 0, '}', 0, 'x', 0 },
        { 5, 80, 'C', 0, 'O', 0, 'N', 0, '.', 0, 't', 0, 'x', 0, 't', 0 },
        { 6, 1, 'a', 0, 'b', 0, 'c', 0, 'd', 0 },
        { 7, 3, 'a', 0, 'b', 0, 'c', 0, 'd', 0 },
    };

    for (const auto& bytes : examples)
    {
        LLVMFuzzerTestOneInput(bytes.data(), bytes.size());
    }

    return 0;
}
#endif
