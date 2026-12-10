#pragma once

#include <atomic>
#include <map>
#include <memory>
#include <string>
#include <string_view>
#include <utility>

namespace ElevatedShortcutApproval
{
    enum class Status
    {
        Unapproved,
        Pending,
        Launching,
        Approved,
        Removed,
    };

    using Approval = std::shared_ptr<std::atomic<Status>>;

    class Attempt
    {
    public:
        explicit Attempt(Approval approval) :
            approval(std::move(approval))
        {
            auto unapproved = Status::Unapproved;
            firstUse = this->approval && this->approval->compare_exchange_strong(unapproved, Status::Pending);
        }

        Attempt(const Attempt&) = delete;
        Attempt& operator=(const Attempt&) = delete;

        ~Attempt()
        {
            if (firstUse)
            {
                auto pending = Status::Pending;
                if (!approval->compare_exchange_strong(pending, Status::Unapproved) && pending == Status::Launching)
                {
                    approval->compare_exchange_strong(pending, Status::Unapproved);
                }
            }
        }

        bool IsFirstUse() const { return firstUse; }

        bool CanLaunch() const
        {
            return approval && approval->load() == (firstUse ? Status::Pending : Status::Approved);
        }

        template<typename Confirm, typename RequestElevation>
        bool TryAuthorizeDispatch(Confirm confirm, RequestElevation requestElevation)
        {
            if (!CanLaunch() || (firstUse && (!confirm() || !CanLaunch() || !requestElevation())))
            {
                return false;
            }
            // This is the last approval check before handing the request to Windows.
            auto expected = firstUse ? Status::Pending : Status::Approved;
            return approval && approval->compare_exchange_strong(expected, firstUse ? Status::Launching : Status::Approved);
        }

        void RememberSuccessfulLaunch()
        {
            if (firstUse)
            {
                auto launching = Status::Launching;
                approval->compare_exchange_strong(launching, Status::Approved);
            }
        }

        void ForgetRememberedApproval()
        {
            auto approved = Status::Approved;
            approval->compare_exchange_strong(approved, Status::Unapproved);
        }

    private:
        Approval approval;
        bool firstUse = false;
    };

    class Mappings
    {
    public:
        Approval ReuseOrCreateApproval(std::wstring_view section,
                                       std::wstring_view entry,
                                       const Mappings& previous)
        {
            if (entry.empty())
            {
                return {};
            }

            const auto key = std::pair{ std::wstring(section), std::wstring(entry) };
            const auto prior = previous.mappings.find(key);
            auto [current, inserted] = mappings.try_emplace(key);
            if (inserted)
            {
                current->second = prior != previous.mappings.end() ? prior->second :
                                                                     std::make_shared<std::atomic<Status>>(Status::Unapproved);
            }

            return current->second;
        }

        void ReplaceWith(Mappings next)
        {
            for (const auto& [key, approval] : mappings)
            {
                if (!next.mappings.contains(key))
                {
                    approval->store(Status::Removed);
                }
            }
            mappings = std::move(next.mappings);
        }

        // For a set loaded on the side that is about to replace current (Keyboard Manager's profile
        // switch and reload): every entry that current has too takes current's approval, and replace
        // is called with the approval it had and the one it takes, to update the shortcuts that hold
        // it. The approvals of current without an entry here are marked removed.
        template<typename Replace>
        void ReuseApprovalsOf(const Mappings& current, Replace replace) noexcept
        {
            for (auto& [key, approval] : mappings)
            {
                const auto prior = current.mappings.find(key);
                if (prior != current.mappings.end() && prior->second != approval)
                {
                    replace(approval, prior->second);
                    approval = prior->second;
                }
            }

            for (const auto& [key, approval] : current.mappings)
            {
                if (!mappings.contains(key))
                {
                    approval->store(Status::Removed);
                }
            }
        }

        void Swap(Mappings& other) noexcept
        {
            mappings.swap(other.mappings);
        }

    private:
        std::map<std::pair<std::wstring, std::wstring>, Approval> mappings;
    };
}
