#pragma warning disable IDE0073, SA1636
// Copyright (c) Brice Lambson
// The Brice Lambson licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.  Code forked from Brice Lambson's https://github.com/bricelam/ImageResizer/
#pragma warning restore IDE0073, SA1636
using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ImageResizer.Models;
using ImageResizer.Views;

namespace ImageResizer.ViewModels
{
    public partial class ResultsViewModel : ObservableObject
    {
        private readonly IMainView _mainView;

        public ResultsViewModel(IMainView mainView, IEnumerable<ResizeError> errors)
            : this(mainView, errors, [])
        {
        }

        public ResultsViewModel(
            IMainView mainView,
            IEnumerable<ResizeError> errors,
            IEnumerable<ResizeCopyNotice> savedCopies)
        {
            _mainView = mainView;
            var errorList = errors?.ToList() ?? [];
            var savedCopyList = savedCopies?.ToList() ?? [];
            Errors = errorList;
            SavedCopies = savedCopyList;
            HasErrors = errorList.Count > 0;
            HasSavedCopies = savedCopyList.Count > 0;
        }

        public IEnumerable<ResizeError> Errors { get; }

        public IEnumerable<ResizeCopyNotice> SavedCopies { get; }

        public bool HasErrors { get; }

        public bool HasSavedCopies { get; }

        [RelayCommand]
        public void Close() => _mainView.Close();
    }
}
