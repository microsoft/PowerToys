// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Text;

namespace Peek.FilePreviewer.Previewers.SqlitePreviewer.Models
{
    public class SqliteColumnInfo
    {
        public string Name { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public bool IsPrimaryKey { get; set; }

        public bool IsNotNull { get; set; }

        public bool IsIncluded { get; set; } = true;

        /// <summary>
        /// Gets or sets sanitized key used for WinUI binding paths and row dictionary keys.
        /// Computed after all columns are loaded to handle potential collisions.
        /// </summary>
        public string BindingKey { get; set; } = string.Empty;

        public string DisplayText
        {
            get
            {
                var sb = new StringBuilder(Name);
                if (!string.IsNullOrEmpty(Type))
                {
                    sb.Append(' ');
                    sb.Append(Type);
                }

                if (IsPrimaryKey)
                {
                    sb.Append(" (PK)");
                }
                else if (IsNotNull)
                {
                    sb.Append(" NOT NULL");
                }

                return sb.ToString();
            }
        }
    }
}
