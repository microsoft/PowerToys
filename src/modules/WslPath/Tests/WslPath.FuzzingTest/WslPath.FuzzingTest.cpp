#include "../../PathConversion.h"

#include <cstdint>
#include <cstdlib>

extern "C" int LLVMFuzzerTestOneInput(const uint8_t* data, size_t size)
{
    const std::wstring input(data, data + size);
    for (const auto& candidate : { input, LR"(C:\)" + input, LR"(\\wsl.localhost\Ubuntu\)" + input })
    {
        const auto result = wsl_path::convert(candidate);
        if (result && (result->empty() || result->front() != L'/' ||
                       result->find_first_of(std::wstring_view{ L"\\\0\r\n", 4 }) != std::wstring::npos))
        {
            std::abort();
        }
    }
    return 0;
}
