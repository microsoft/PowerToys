#pragma once
#include "pch.h"
#include "srwlock.h"

#include "Enumerating.h"

#include "Randomizer.h"
#include "MetadataTypes.h"
#include "MetadataPatternExtractor.h"

#include "PowerRenameInterfaces.h"

#define DEFAULT_FLAGS 0

constexpr HRESULT PowerRenameInvalidRegularExpression = MAKE_HRESULT(SEVERITY_ERROR, FACILITY_ITF, 0x201);

class CPowerRenameRegEx : public IPowerRenameRegEx
{
public:
    // IUnknown
    IFACEMETHODIMP QueryInterface(_In_ REFIID iid, _Outptr_ void** resultInterface);
    IFACEMETHODIMP_(ULONG) AddRef();
    IFACEMETHODIMP_(ULONG) Release();

    // IPowerRenameRegEx
    IFACEMETHODIMP Advise(_In_ IPowerRenameRegExEvents* regExEvents, _Out_ DWORD* cookie);
    IFACEMETHODIMP UnAdvise(_In_ DWORD cookie);
    IFACEMETHODIMP GetSearchTerm(_Outptr_ PWSTR* searchTerm);
    IFACEMETHODIMP PutSearchTerm(_In_ PCWSTR searchTerm, bool forceRenaming);
    IFACEMETHODIMP GetReplaceTerm(_Outptr_ PWSTR* replaceTerm);
    IFACEMETHODIMP PutReplaceTerm(_In_ PCWSTR replaceTerm, bool forceRenaming);
    IFACEMETHODIMP GetFlags(_Out_ DWORD* flags);
    IFACEMETHODIMP PutFlags(_In_ DWORD flags);
    IFACEMETHODIMP PutFileTime(_In_ SYSTEMTIME fileTime, _In_ FILETIME utcFileTime);
    IFACEMETHODIMP ResetFileTime();
    IFACEMETHODIMP PutMetadataPatterns(_In_ const PowerRenameLib::MetadataPatternMap& patterns);
    IFACEMETHODIMP ResetMetadata();
    IFACEMETHODIMP GetMetadataType(_Out_ PowerRenameLib::MetadataType* metadataType);
    IFACEMETHODIMP Replace(_In_ PCWSTR source, _Outptr_ PWSTR* result, unsigned long& enumIndex);
    IFACEMETHODIMP GetSearchTermValid(_Out_ bool* valid);
    
    // Get current metadata type based on flags
    PowerRenameLib::MetadataType GetMetadataType() const;

    static HRESULT s_CreateInstance(_Outptr_ IPowerRenameRegEx** renameRegEx);
    static HRESULT s_CreateInstance(bool useBoostLib, _Outptr_ IPowerRenameRegEx** renameRegEx);

protected:
    CPowerRenameRegEx();
    explicit CPowerRenameRegEx(bool useBoostLib);
    virtual ~CPowerRenameRegEx();

    void _OnSearchTermChanged();
    void _OnReplaceTermChanged();
    void _OnFlagsChanged();
    void _OnFileTimeChanged();
    void _OnMetadataChanged();
    HRESULT _OnEnumerateOrRandomizeItemsChanged();
    void _ValidateSearchTerm();
    PowerRenameLib::MetadataType _GetMetadataTypeFromFlags() const;

    size_t _Find(std::wstring data, std::wstring toSearch, bool caseInsensitive, size_t pos);

    bool _useBoostLib = false;
    DWORD m_flags = DEFAULT_FLAGS;
    PWSTR m_searchTerm = nullptr;
    bool m_searchTermValid = true;
    PWSTR m_replaceTerm = nullptr;
    std::wstring m_RawReplaceTerm; 

    SYSTEMTIME m_fileTime = { 0 };
    FILETIME m_utcFileTime = { 0 };
    bool m_useFileTime = false;

    PowerRenameLib::MetadataPatternMap m_metadataPatterns;
    bool m_useMetadata = false;

    CSRWLock m_lock;
    CSRWLock m_lockEvents;

    DWORD m_cookie = 0;

    std::vector<Enumerator> m_enumerators;
    std::vector<int32_t> m_replaceWithEnumeratorOffsets;

    std::vector<Randomizer> m_randomizer;
    std::vector<int32_t> m_replaceWithRandomizerOffsets;

    struct RENAME_REGEX_EVENT
    {
        IPowerRenameRegExEvents* pEvents;
        DWORD cookie;
    };

    _Guarded_by_(m_lockEvents) std::vector<RENAME_REGEX_EVENT> m_renameRegExEvents;

    long m_refCount = 0;
};