// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;

namespace PowerDisplay.Common.Models
{
    /// <summary>
    /// Monitor operation result
    /// </summary>
    public readonly struct MonitorOperationResult
    {
        /// <summary>
        /// Gets a value indicating whether the operation was successful
        /// </summary>
        public bool IsSuccess { get; }

        /// <summary>
        /// Gets a value indicating whether the operation was superseded by a newer request for the
        /// same monitor and feature before it completed.
        /// </summary>
        public bool IsSuperseded { get; }

        /// <summary>
        /// Gets error message
        /// </summary>
        public string? ErrorMessage { get; }

        /// <summary>
        /// Gets system error code
        /// </summary>
        public int? ErrorCode { get; }

        /// <summary>
        /// Gets operation timestamp
        /// </summary>
        public DateTime Timestamp { get; }

        private MonitorOperationResult(bool isSuccess, string? errorMessage = null, int? errorCode = null, bool isSuperseded = false)
        {
            IsSuccess = isSuccess;
            IsSuperseded = isSuperseded;
            ErrorMessage = errorMessage;
            ErrorCode = errorCode;
            Timestamp = DateTime.Now;
        }

        /// <summary>
        /// Creates a successful result
        /// </summary>
        public static MonitorOperationResult Success() => new(true);

        /// <summary>
        /// Creates a superseded result indicating a newer write replaced this request.
        /// </summary>
        public static MonitorOperationResult Superseded() => new(false, "Superseded by a newer request", isSuperseded: true);

        /// <summary>
        /// Creates a failed result
        /// </summary>
        public static MonitorOperationResult Failure(string errorMessage, int? errorCode = null)
            => new(false, errorMessage, errorCode);

        public override string ToString()
        {
            if (IsSuccess)
            {
                return "Success";
            }

            return IsSuperseded ? "Superseded" : $"Failed: {ErrorMessage}";
        }
    }
}
