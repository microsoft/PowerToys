#include <Windows.h>

// Built without signing as the real named-pipe client for PipeCallerAuthTests.
int wmain(int argc, wchar_t** argv)
{
    if (argc != 3)
    {
        return 1;
    }

    const HANDLE stop = OpenEventW(SYNCHRONIZE, FALSE, argv[2]);
    if (!stop)
    {
        return 1;
    }
    const HANDLE pipe = CreateFileW(argv[1], GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING, 0, nullptr);
    if (pipe == INVALID_HANDLE_VALUE)
    {
        CloseHandle(stop);
        return 1;
    }

    const auto result = WaitForSingleObject(stop, 30'000);
    CloseHandle(pipe);
    CloseHandle(stop);
    return result == WAIT_OBJECT_0 ? 0 : 1;
}
