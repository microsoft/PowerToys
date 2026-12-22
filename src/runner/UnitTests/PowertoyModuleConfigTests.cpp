// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

#include "pch.h"
#include "CppUnitTest.h"

#include "../powertoy_module.h"

#include <climits>
#include <cwchar>
#include <functional>
#include <string>

using namespace Microsoft::VisualStudio::CppUnitTestFramework;

namespace
{
    class FakeConfigModule : public PowertoyModuleIface
    {
    public:
        using ConfigHandler = std::function<bool(wchar_t*, int*)>;

        explicit FakeConfigModule(ConfigHandler handler) :
            m_handler(std::move(handler))
        {
        }

        const wchar_t* get_name() override
        {
            return L"FakeConfigModule";
        }

        const wchar_t* get_key() override
        {
            return L"FakeConfigModule";
        }

        bool get_config(wchar_t* buffer, int* buffer_size) override
        {
            return m_handler(buffer, buffer_size);
        }

        void set_config(const wchar_t* /*config*/) override
        {
        }

        void enable() override
        {
            m_enabled = true;
        }

        void disable() override
        {
            m_enabled = false;
        }

        bool is_enabled() override
        {
            return m_enabled;
        }

        void destroy() override
        {
            delete this;
        }

    private:
        ConfigHandler m_handler;
        bool m_enabled = false;
    };

    PowertoyModule make_test_module(FakeConfigModule::ConfigHandler handler)
    {
        return PowertoyModule(new FakeConfigModule(std::move(handler)), nullptr);
    }

    bool serialize_string_to_buffer(const std::wstring& payload, wchar_t* buffer, int* buffer_size)
    {
        Assert::IsNotNull(buffer_size);
        const int required_size = static_cast<int>(payload.size() + 1);
        if (buffer == nullptr || *buffer_size < required_size)
        {
            *buffer_size = required_size;
            return false;
        }

        Assert::AreEqual(static_cast<errno_t>(0), wcscpy_s(buffer, static_cast<size_t>(*buffer_size), payload.c_str()));
        return true;
    }
}

namespace RunnerUnitTests
{
    TEST_CLASS (PowertoyModuleConfigTests)
    {
    public:
        TEST_METHOD_INITIALIZE(InitializeApartment)
        {
            winrt::init_apartment(winrt::apartment_type::single_threaded);
        }

        TEST_METHOD_CLEANUP(UninitializeApartment)
        {
            winrt::uninit_apartment();
        }

        TEST_METHOD (StandardTwoCallValidConfig)
        {
            int calls = 0;
            const std::wstring payload = L"{\"name\":\"Sample\",\"properties\":{\"flag\":{\"value\":true}}}";
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                ++calls;
                return serialize_string_to_buffer(payload, buffer, size);
            });

            const auto config = module.json_config();
            Assert::IsTrue(config.has_value());
            Assert::AreEqual(std::wstring{ L"Sample" }, std::wstring{ config->GetNamedString(L"name").c_str() });
            Assert::IsTrue(config->GetNamedObject(L"properties").GetNamedObject(L"flag").GetNamedBoolean(L"value"));
            Assert::AreEqual(2, calls);
        }

        TEST_METHOD (ProbeReturningTrueWithValidSizeStillParses)
        {
            int calls = 0;
            const std::wstring payload = L"{\"properties\":{}}";
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                ++calls;
                Assert::IsNotNull(size);
                const int requiredSize = static_cast<int>(payload.size() + 1);
                if (buffer == nullptr)
                {
                    *size = requiredSize;
                    return true;
                }

                Assert::AreEqual(requiredSize, *size);
                Assert::AreEqual(static_cast<errno_t>(0), wcscpy_s(buffer, static_cast<size_t>(*size), payload.c_str()));
                return true;
            });

            const auto config = module.json_config();
            Assert::IsTrue(config.has_value());
            Assert::IsTrue(config->HasKey(L"properties"));
            Assert::AreEqual(2, calls);
        }

        TEST_METHOD (ValidEmptyJsonObjectParses)
        {
            const auto module = make_test_module([](wchar_t* buffer, int* size) {
                return serialize_string_to_buffer(L"{}", buffer, size);
            });

            const auto config = module.json_config();
            Assert::IsTrue(config.has_value());
            Assert::AreEqual(0U, config->Size());
        }

        TEST_METHOD (ValidUnicodeAndSurrogatePairPayloadParses)
        {
            const std::wstring unicodeText = L"\x65E5\x672C\x8A9E_caf\x00E9_\U0001F680";
            const std::wstring payload = L"{\"label\":\"" + unicodeText + L"\"}";
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                return serialize_string_to_buffer(payload, buffer, size);
            });

            const auto config = module.json_config();
            Assert::IsTrue(config.has_value());
            Assert::AreEqual(unicodeText, std::wstring{ config->GetNamedString(L"label").c_str() });
        }

        TEST_METHOD (ValidLargePayloadParses)
        {
            const std::wstring largeValue(5000, L'a');
            const std::wstring payload = L"{\"data\":\"" + largeValue + L"\"}";
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                return serialize_string_to_buffer(payload, buffer, size);
            });

            const auto config = module.json_config();
            Assert::IsTrue(config.has_value());
            Assert::AreEqual(largeValue, std::wstring{ config->GetNamedString(L"data").c_str() });
        }

        TEST_METHOD (StubReturningFalseWithZeroSizeReturnsNullopt)
        {
            int calls = 0;
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                ++calls;
                Assert::IsNull(buffer);
                Assert::IsNotNull(size);
                Assert::AreEqual(0, *size);
                return false;
            });

            const auto config = module.json_config();
            Assert::IsFalse(config.has_value());
            Assert::AreEqual(1, calls);
        }

        TEST_METHOD (StubReturningTrueWithZeroSizeReturnsNullopt)
        {
            int calls = 0;
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                ++calls;
                Assert::IsNull(buffer);
                Assert::IsNotNull(size);
                Assert::AreEqual(0, *size);
                return true;
            });

            const auto config = module.json_config();
            Assert::IsFalse(config.has_value());
            Assert::AreEqual(1, calls);
        }

        TEST_METHOD (NegativeAndNullOnlyProbeSizesReturnNullopt)
        {
            for (const int probeSize : { -1, INT_MIN, 0, 1 })
            {
                int calls = 0;
                const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                    ++calls;
                    Assert::IsNull(buffer);
                    Assert::IsNotNull(size);
                    *size = probeSize;
                    return false;
                });

                const auto config = module.json_config();
                Assert::IsFalse(config.has_value());
                Assert::AreEqual(1, calls);
            }
        }

        TEST_METHOD (FillReturningTrueWithUnwrittenOrEmptyBufferReturnsNullopt)
        {
            for (const bool writeEmptyStringWithPadding : { false, true })
            {
                int calls = 0;
                const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                    ++calls;
                    Assert::IsNotNull(size);
                    if (buffer == nullptr)
                    {
                        *size = 32;
                        return false;
                    }

                    Assert::AreEqual(32, *size);
                    if (writeEmptyStringWithPadding)
                    {
                        buffer[0] = L'\0';
                        for (size_t i = 1; i < static_cast<size_t>(*size); ++i)
                        {
                            buffer[i] = static_cast<wchar_t>(0xFEFE);
                        }
                    }
                    return true;
                });

                const auto config = module.json_config();
                Assert::IsFalse(config.has_value());
                Assert::AreEqual(2, calls);
            }
        }

        TEST_METHOD (FillReturningFalseWithoutGrowingReturnsNullopt)
        {
            for (const int failedSize : { 32, 16, 0, -1 })
            {
                int calls = 0;
                const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                    ++calls;
                    Assert::IsNotNull(size);
                    if (buffer == nullptr)
                    {
                        *size = 32;
                        return false;
                    }

                    Assert::AreEqual(32, *size);
                    *size = failedSize;
                    return false;
                });

                const auto config = module.json_config();
                Assert::IsFalse(config.has_value());
                Assert::AreEqual(2, calls);
            }
        }

        TEST_METHOD (ConfigGrowsBetweenProbeAndFillRetriesAndSucceeds)
        {
            int calls = 0;
            const std::wstring smallPayload = L"{\"v\":1}";
            const std::wstring largePayload = L"{\"v\":2,\"extra\":\"grown-between-calls\"}";
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                ++calls;
                if (calls == 1)
                {
                    return serialize_string_to_buffer(smallPayload, buffer, size);
                }

                return serialize_string_to_buffer(largePayload, buffer, size);
            });

            const auto config = module.json_config();
            Assert::IsTrue(config.has_value());
            Assert::AreEqual(2.0, config->GetNamedNumber(L"v"));
            Assert::AreEqual(std::wstring{ L"grown-between-calls" }, std::wstring{ config->GetNamedString(L"extra").c_str() });
            Assert::AreEqual(3, calls);
        }

        TEST_METHOD (ConfigGrowingIndefinitelyStopsAtBoundedAttempts)
        {
            int calls = 0;
            int expectedIncomingSize = 0;
            int nextSize = 16;
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                ++calls;
                Assert::IsNotNull(size);
                if (calls == 1)
                {
                    Assert::IsNull(buffer);
                }
                else
                {
                    Assert::IsNotNull(buffer);
                }
                Assert::AreEqual(expectedIncomingSize, *size);
                *size = nextSize;
                expectedIncomingSize = nextSize;
                nextSize += 16;
                return false;
            });

            const auto config = module.json_config();
            Assert::IsFalse(config.has_value());
            // 1 initial size probe + 4 bounded fill attempts.
            Assert::AreEqual(5, calls);
        }

        TEST_METHOD (ConfigShrinksBetweenProbeAndFillIgnoresTrailingNullsAndDebugFill)
        {
            const std::wstring shortPayload = L"{\"a\":1}";
            for (const wchar_t trailingChar : { L'\0', static_cast<wchar_t>(0xFEFE) })
            {
                int calls = 0;
                const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                    ++calls;
                    Assert::IsNotNull(size);
                    if (buffer == nullptr)
                    {
                        *size = 64;
                        return false;
                    }

                    Assert::AreEqual(64, *size);
                    std::wmemcpy(buffer, shortPayload.c_str(), shortPayload.size());
                    buffer[shortPayload.size()] = L'\0';
                    for (size_t i = shortPayload.size() + 1; i < static_cast<size_t>(*size); ++i)
                    {
                        buffer[i] = trailingChar;
                    }
                    return true;
                });

                const auto config = module.json_config();
                Assert::IsTrue(config.has_value());
                Assert::AreEqual(1.0, config->GetNamedNumber(L"a"));
                Assert::AreEqual(2, calls);
            }
        }

        TEST_METHOD (ExactCapacityWriteWithoutNullTerminatorStillParses)
        {
            const std::wstring payload = L"{\"ok\":true}";
            const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                Assert::IsNotNull(size);
                const int payloadLength = static_cast<int>(payload.size());
                if (buffer == nullptr)
                {
                    *size = payloadLength;
                    return false;
                }

                Assert::AreEqual(payloadLength, *size);
                std::wmemcpy(buffer, payload.c_str(), payload.size());
                return true;
            });

            const auto config = module.json_config();
            Assert::IsTrue(config.has_value());
            Assert::IsTrue(config->GetNamedBoolean(L"ok"));
        }

        TEST_METHOD (MalformedJsonThrowsHresultError)
        {
            for (const std::wstring& malformed : { std::wstring{ L"{\"broken\":" }, std::wstring{ L"{" }, std::wstring{ L"   " } })
            {
                const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                    return serialize_string_to_buffer(malformed, buffer, size);
                });

                Assert::ExpectException<winrt::hresult_error>([&] {
                    [[maybe_unused]] const auto config = module.json_config();
                });
            }
        }

        TEST_METHOD (NonObjectJsonRootThrowsHresultError)
        {
            for (const std::wstring& nonObject : { std::wstring{ L"[]" }, std::wstring{ L"123" }, std::wstring{ L"\"text\"" }, std::wstring{ L"null" } })
            {
                const auto module = make_test_module([&](wchar_t* buffer, int* size) {
                    return serialize_string_to_buffer(nonObject, buffer, size);
                });

                Assert::ExpectException<winrt::hresult_error>([&] {
                    [[maybe_unused]] const auto config = module.json_config();
                });
            }
        }

        TEST_METHOD (MovedFromModuleReturnsNullopt)
        {
            int calls = 0;
            auto original = make_test_module([&](wchar_t* buffer, int* size) {
                ++calls;
                return serialize_string_to_buffer(L"{\"alive\":true}", buffer, size);
            });
            const auto moved = std::move(original);

            Assert::IsFalse(original.json_config().has_value());
            Assert::AreEqual(0, calls);

            const auto config = moved.json_config();
            Assert::IsTrue(config.has_value());
            Assert::IsTrue(config->GetNamedBoolean(L"alive"));
            Assert::AreEqual(2, calls);
        }
    };
}
