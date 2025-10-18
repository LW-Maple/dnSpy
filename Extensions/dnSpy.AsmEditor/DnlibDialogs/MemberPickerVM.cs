/*
    Copyright (C) 2014-2019 de4dot@gmail.com

    This file is part of dnSpy

    dnSpy is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    dnSpy is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with dnSpy.  If not, see <http://www.gnu.org/licenses/>.
*/

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Data;
using System.Windows.Input;
using dnlib.DotNet;
using dnSpy.AsmEditor.Properties;
using dnSpy.AsmEditor.ViewHelpers;
using dnSpy.Contracts.Decompiler;
using dnSpy.Contracts.Documents;
using dnSpy.Contracts.Documents.TreeView;
using dnSpy.Contracts.Images;
using dnSpy.Contracts.MVVM;
using dnSpy.Contracts.Search;
using dnSpy.Contracts.TreeView;
using dnSpy.Contracts.Utilities;

namespace dnSpy.AsmEditor.DnlibDialogs {
    sealed class MemberPickerVM : ViewModelBase {
        const int DEFAULT_DELAY_SEARCH_MS = 100;

        readonly ModuleDef ownerModule;
        readonly IDsDocument? ownerDocument;

#if DEBUG
        static MemberPickerVM() => RunSelfTests();
#endif

        public IOpenAssembly OpenAssembly {
            set => openAssembly = value;
        }
        IOpenAssembly? openAssembly;

        public ICommand OpenCommand => new RelayCommand(a => OpenNewAssembly(), a => CanOpenAssembly);

        public bool CanOpenAssembly {
            get => true;
            set {
                if (canOpenAssembly != value) {
                    canOpenAssembly = value;
                    OnPropertyChanged(nameof(CanOpenAssembly));
                }
            }
        }
        bool canOpenAssembly = true;

        public object? SelectedItem {
            get => selectedItem;
            set {
                if (selectedItem != value) {
                    selectedItem = value;
                    OnPropertyChanged(nameof(SelectedItem));
                    if (value is not null) {
                        searchResult = null;
                        OnPropertyChanged(nameof(SearchResult));
                    }
                    HasErrorUpdated();
                }
            }
        }
        object? selectedItem;

        public object? SelectedDnlibObject {
            get {
                var res = SearchResult;
                if (res is not null) {
                    var obj = res.Object;

                    if (obj is AssemblyDef && filter.GetResult((AssemblyDef)obj).IsMatch)
                        return res.Document;
                    if (obj is ModuleDef && filter.GetResult((ModuleDef)obj).IsMatch)
                        return res.Document;
                    if (obj is IDsDocument && filter.GetResult((IDsDocument)obj).IsMatch)
                        return (IDsDocument)obj;
                    if (obj is string && filter.GetResult((string)obj, res.Document).IsMatch)
                        return (string)obj;
                    if (obj is TypeDef && filter.GetResult((TypeDef)obj).IsMatch)
                        return obj;
                    if (obj is FieldDef && filter.GetResult((FieldDef)obj).IsMatch)
                        return obj;
                    if (obj is MethodDef && filter.GetResult((MethodDef)obj).IsMatch)
                        return obj;
                    if (obj is PropertyDef && filter.GetResult((PropertyDef)obj).IsMatch)
                        return obj;
                    if (obj is EventDef && filter.GetResult((EventDef)obj).IsMatch)
                        return obj;
                    if (obj is AssemblyRef && filter.GetResult((AssemblyRef)obj).IsMatch)
                        return (AssemblyRef)obj;
                    if (obj is ModuleRef && filter.GetResult((ModuleRef)obj).IsMatch)
                        return (ModuleRef)obj;
                }

                var item = documentTreeView.TreeView.FromImplNode(SelectedItem);
                if (item is not null) {
                    if (item is AssemblyDocumentNode && filter.GetResult(((AssemblyDocumentNode)item).Document.AssemblyDef!).IsMatch)
                        return ((AssemblyDocumentNode)item).Document;
                    else if (item is ModuleDocumentNode && filter.GetResult(((ModuleDocumentNode)item).Document.ModuleDef!).IsMatch)
                        return ((ModuleDocumentNode)item).Document;
                    else if (item is DsDocumentNode && filter.GetResult(((DsDocumentNode)item).Document).IsMatch)
                        return ((DsDocumentNode)item).Document;
                    if (item is NamespaceNode && filter.GetResult(((NamespaceNode)item).Name, ((ModuleDocumentNode)((NamespaceNode)item).TreeNode.Parent!.Data).Document).IsMatch)
                        return ((NamespaceNode)item).Name;
                    if (item is TypeNode && filter.GetResult(((TypeNode)item).TypeDef).IsMatch)
                        return ((TypeNode)item).TypeDef;
                    if (item is FieldNode && filter.GetResult(((FieldNode)item).FieldDef).IsMatch)
                        return ((FieldNode)item).FieldDef;
                    if (item is MethodNode && filter.GetResult(((MethodNode)item).MethodDef).IsMatch)
                        return ((MethodNode)item).MethodDef;
                    if (item is PropertyNode && filter.GetResult(((PropertyNode)item).PropertyDef).IsMatch)
                        return ((PropertyNode)item).PropertyDef;
                    if (item is EventNode && filter.GetResult(((EventNode)item).EventDef).IsMatch)
                        return ((EventNode)item).EventDef;
                    if (item is AssemblyReferenceNode && filter.GetResult(((AssemblyReferenceNode)item).AssemblyRef).IsMatch)
                        return ((AssemblyReferenceNode)item).AssemblyRef;
                    if (item is ModuleReferenceNode && filter.GetResult(((ModuleReferenceNode)item).ModuleRef).IsMatch)
                        return ((ModuleReferenceNode)item).ModuleRef;
                }

                return null;
            }
        }

        public bool TooManyResults {
            get => tooManyResults;
            set {
                if (tooManyResults != value) {
                    tooManyResults = value;
                    OnPropertyChanged(nameof(TooManyResults));
                }
            }
        }
        bool tooManyResults;

        public ICollectionView SearchResultsCollectionView => searchResultsCollectionView;
        readonly ListCollectionView searchResultsCollectionView;

        public ObservableCollection<ISearchResult> SearchResults { get; }

        public ISearchResult? SelectedSearchResult {
            get => selectedSearchResult;
            set {
                if (selectedSearchResult != value) {
                    selectedSearchResult = value;
                    OnPropertyChanged(nameof(SelectedSearchResult));
                }
            }
        }
        ISearchResult? selectedSearchResult;

        public string? TokenStatusMessage {
            get => tokenStatusMessage;
            private set {
                if (tokenStatusMessage != value) {
                    tokenStatusMessage = value;
                    OnPropertyChanged(nameof(TokenStatusMessage));
                    OnPropertyChanged(nameof(HasTokenStatusMessage));
                }
            }
        }
        string? tokenStatusMessage;
        public bool HasTokenStatusMessage => !string.IsNullOrEmpty(tokenStatusMessage);

        public string SearchText {
            get => searchText;
            set {
                if (searchText != value) {
                    bool hasSearchTextChanged = string.IsNullOrEmpty(searchText) != string.IsNullOrEmpty(value);
                    searchText = value;
                    OnPropertyChanged(nameof(SearchText));
                    if (hasSearchTextChanged)
                        OnPropertyChanged(nameof(HasSearchText));
                    if (string.IsNullOrWhiteSpace(value))
                        TokenStatusMessage = null;
                    delayedSearch.Start();
                }
            }
        }
        string searchText = string.Empty;
        readonly DelayedAction delayedSearch;

        public bool HasSearchText => !string.IsNullOrEmpty(searchText);

        public ISearchResult? SearchResult {
            get => searchResult;
            set {
                if (searchResult != value) {
                    searchResult = value;
                    OnPropertyChanged(nameof(SearchResult));
                    if (value is not null) {
                        selectedItem = null;
                        OnPropertyChanged(nameof(SelectedItem));
                    }
                    HasErrorUpdated();
                }
            }
        }
        ISearchResult? searchResult;

        public ObservableCollection<DecompilerVM> AllLanguages => allDecompilers;
        readonly ObservableCollection<DecompilerVM> allDecompilers;

        public DecompilerVM Language {
            get => decompiler;
            set {
                if (decompiler != value) {
                    decompiler = value;
                    OnPropertyChanged(nameof(Language));
                    RefreshTreeView();
                }
            }
        }
        DecompilerVM decompiler;
        readonly IDecompilerService decompilerService;
        readonly IDocumentTreeView documentTreeView;
        readonly IDocumentTreeNodeFilter filter;
        readonly IDocumentSearcherProvider fileSearcherProvider;

        public bool SyntaxHighlight { get; set; }
        public string Title { get; }
        bool CaseSensitive { get; }
        bool MatchWholeWords { get; }
        bool MatchAnySearchTerm { get; }

        public MemberPickerVM(IDocumentSearcherProvider fileSearcherProvider, IDocumentTreeView documentTreeView, IDecompilerService decompilerService, IDocumentTreeNodeFilter filter, string title, IEnumerable<IDsDocument> assemblies, ModuleDef ownerModule) {
            Title = title;
            this.fileSearcherProvider = fileSearcherProvider;
            this.decompilerService = decompilerService;
            this.documentTreeView = documentTreeView;
            this.ownerModule = ownerModule ?? throw new ArgumentNullException(nameof(ownerModule));
            allDecompilers = new ObservableCollection<DecompilerVM>(decompilerService.AllDecompilers.Select(a => new DecompilerVM(a)));
            decompiler = allDecompilers.FirstOrDefault(a => a.Decompiler == decompilerService.Decompiler) ?? throw new InvalidOperationException();
            this.filter = filter;
            delayedSearch = new DelayedAction(DEFAULT_DELAY_SEARCH_MS, DelayStartSearch);
            SearchResults = new ObservableCollection<ISearchResult>();
            searchResultsCollectionView = (ListCollectionView)CollectionViewSource.GetDefaultView(SearchResults);
            searchResultsCollectionView.CustomSort = new SearchResult_Comparer();

            foreach (var file in assemblies)
                documentTreeView.DocumentService.ForceAdd(file, false, null);

            ownerDocument = FindDocument(ownerModule);
            documentTreeView.DocumentService.CollectionChanged += (s, e) => Restart();

            CaseSensitive = false;
            MatchWholeWords = false;
            MatchAnySearchTerm = false;
            RefreshTreeView();
        }

        public bool SelectItem(object? item) {
            var node = documentTreeView.FindNode(item);
            if (node is null)
                return false;

            documentTreeView.TreeView.SelectItems(new TreeNodeData[] { node });
            SelectedItem = documentTreeView.TreeView.ToImplNode(node);

            return true;
        }

        void RefreshTreeView() {
            documentTreeView.SetDecompiler(Language.Decompiler);
            Restart();
        }

        void OpenNewAssembly() {
            if (openAssembly is null)
                throw new InvalidOperationException();

            var file = openAssembly.Open();
            if (file is null)
                return;

            documentTreeView.DocumentService.GetOrAdd(file);
        }

        void DelayStartSearch() => Restart();

        void StartSearch() {
            CancelSearch();
            if (string.IsNullOrEmpty(SearchText))
                SearchResults.Clear();
            else {
                var options = new DocumentSearcherOptions {
                    SearchComparer = SearchComparerFactory.Create(SearchText, CaseSensitive, MatchWholeWords, MatchAnySearchTerm),
                    Filter = filter,
                    SearchDecompiledData = false,
                };
                fileSearcher = fileSearcherProvider.Create(options, documentTreeView);
                fileSearcher.SyntaxHighlight = SyntaxHighlight;
                fileSearcher.Decompiler = Language.Decompiler;
                fileSearcher.OnSearchCompleted += FileSearcher_OnSearchCompleted;
                fileSearcher.OnNewSearchResults += FileSearcher_OnNewSearchResults;
                fileSearcher.Start(documentTreeView.TreeView.Root.DataChildren.OfType<DsDocumentNode>());
            }
        }
        IDocumentSearcher? fileSearcher;
        bool searchCompleted;

        void FileSearcher_OnSearchCompleted(object? sender, EventArgs e) {
            if (sender is null || sender != fileSearcher || searchCompleted)
                return;
            searchCompleted = true;
            SearchResults.Remove(fileSearcher!.SearchingResult!);
            TooManyResults = fileSearcher.TooManyResults;
        }

        void FileSearcher_OnNewSearchResults(object? sender, SearchResultEventArgs e) {
            if (sender is null || sender != fileSearcher)
                return;
            Debug.Assert(!searchCompleted);
            if (searchCompleted)
                return;
            foreach (var vm in e.Results)
                SearchResults.Add(vm);
        }

        public void Restart() {
            StopSearch();
            SearchResults.Clear();
            if (!TryHandleTokenSearch())
                StartSearch();
        }

        void StopSearch() {
            CancelSearch();
            delayedSearch.Cancel();
        }

        public void Clear() {
            SearchText = string.Empty;
            StopSearch();
            SearchResults.Clear();
        }

        void CancelSearch() {
            TooManyResults = false;
            delayedSearch.Cancel();
            if (fileSearcher is not null) {
                fileSearcher.Cancel();
                fileSearcher = null;
            }
            searchCompleted = false;
        }

        bool TryHandleTokenSearch() {
            TokenStatusMessage = null;
            if (string.IsNullOrWhiteSpace(SearchText))
                return false;

            if (!TryParseMdToken(SearchText, out var token, out var moduleName))
                return false;

            var resolution = TryResolveToken(token, moduleName, out var statusMessage);
            if (resolution is null) {
                if (!string.IsNullOrEmpty(statusMessage))
                    TokenStatusMessage = statusMessage;
                return false;
            }

            TokenStatusMessage = null;
            TooManyResults = false;

            var tokenText = FormatToken(token.Raw);
            var result = new TokenSearchResult(resolution.Method, resolution.Document, tokenText, resolution.Module.Name);
            SearchResults.Add(result);
            SelectedSearchResult = result;
            SearchResult = result;
            return true;
        }

        TokenResolutionResult? TryResolveToken(MDToken token, string? moduleSpecifier, out string? statusMessage) {
            statusMessage = null;
            var candidates = GetCandidateModules(moduleSpecifier, out var moduleStatusMessage);
            if (candidates.Count == 0) {
                statusMessage = moduleStatusMessage;
                return null;
            }

            foreach (var candidate in candidates) {
                var method = ResolveMethod(candidate.Module, token);
                if (method is null)
                    continue;

                var document = candidate.Document ?? FindDocument(candidate.Module) ?? GetFallbackDocument();
                return new TokenResolutionResult(method, candidate.Module, document);
            }

            var moduleNameForMessage = !string.IsNullOrEmpty(moduleSpecifier) ? moduleSpecifier! : candidates[0].Module.Name;
            statusMessage = string.Format(CultureInfo.CurrentCulture, dnSpy_AsmEditor_Resources.PickMember_TokenNotFoundInModule, FormatToken(token.Raw), moduleNameForMessage);
            return null;
        }

        static IMethod? ResolveMethod(ModuleDef module, MDToken token) {
            try {
                var resolved = module.ResolveToken(token.Raw);
                switch (resolved) {
                case MethodDef methodDef:
                    return methodDef;
                case MemberRef memberRef when memberRef.IsMethodRef:
                    return memberRef;
                case MethodSpec methodSpec:
                    return methodSpec;
                default:
                    return null;
                }
            }
            catch (ArgumentException) {
            }
            catch (BadImageFormatException) {
            }
            return null;
        }

        List<ModuleCandidate> GetCandidateModules(string? moduleSpecifier, out string? statusMessage) {
            statusMessage = null;
            var candidates = new List<ModuleCandidate>();
            var seen = new HashSet<ModuleDef>();

            void AddModule(ModuleDef module) {
                if (module is null)
                    return;
                if (!seen.Add(module))
                    return;
                candidates.Add(new ModuleCandidate(module, FindDocument(module)));
            }

            AddModule(ownerModule);

            foreach (var document in documentTreeView.DocumentService.GetDocuments()) {
                foreach (var candidate in document.GetAllChildrenAndSelf()) {
                    var module = candidate.ModuleDef;
                    if (module is not null)
                        AddModule(module);
                }
            }

            if (!string.IsNullOrEmpty(moduleSpecifier)) {
                var normalized = moduleSpecifier!;
                var filtered = candidates.Where(a => ModuleNameMatches(a.Module, normalized)).ToList();
                if (filtered.Count == 0) {
                    statusMessage = string.Format(CultureInfo.CurrentCulture, dnSpy_AsmEditor_Resources.PickMember_TokenModuleNotFound, moduleSpecifier);
                    return new List<ModuleCandidate>();
                }
                return filtered;
            }

            return candidates;
        }

        static bool ModuleNameMatches(ModuleDef module, string moduleName) {
            if (string.Equals(module.Name, moduleName, StringComparison.OrdinalIgnoreCase))
                return true;

            var nameWithoutExtension = Path.GetFileNameWithoutExtension(module.Name);
            if (!string.IsNullOrEmpty(nameWithoutExtension) && string.Equals(nameWithoutExtension, moduleName, StringComparison.OrdinalIgnoreCase))
                return true;

            var asmName = module.Assembly?.Name?.Name;
            if (!string.IsNullOrEmpty(asmName) && string.Equals(asmName, moduleName, StringComparison.OrdinalIgnoreCase))
                return true;

            return false;
        }

        IDsDocument? FindDocument(ModuleDef module) {
            foreach (var document in documentTreeView.DocumentService.GetDocuments()) {
                foreach (var candidate in document.GetAllChildrenAndSelf()) {
                    if (candidate.ModuleDef == module)
                        return candidate;
                }
            }
            return null;
        }

        IDsDocument GetFallbackDocument() {
            var document = ownerDocument ?? documentTreeView.DocumentService.GetDocuments().FirstOrDefault();
            if (document is null)
                throw new InvalidOperationException("No documents available for token search.");
            return document;
        }

        static string FormatToken(uint value) => $"0x{value:X8}";

        static string? NormalizeModuleName(string? text) {
            if (string.IsNullOrWhiteSpace(text))
                return null;

            var value = text.Trim();
            if (value.Length >= 2 && value[0] == '[' && value[value.Length - 1] == ']')
                value = value.Substring(1, value.Length - 2).Trim();

            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        internal static bool TryParseMdToken(string text, out MDToken token, out string? moduleName) {
            token = default;
            moduleName = null;

            if (string.IsNullOrWhiteSpace(text))
                return false;

            var trimmed = text.Trim();
            var separatorIndex = trimmed.LastIndexOf('!');
            if (separatorIndex >= 0) {
                moduleName = NormalizeModuleName(trimmed.Substring(0, separatorIndex));
                trimmed = trimmed.Substring(separatorIndex + 1);
            }

            if (trimmed.Length == 0)
                return false;

            uint rawValue;
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) {
                if (!uint.TryParse(trimmed.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rawValue))
                    return false;
            }
            else {
                if (!uint.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out rawValue))
                    return false;
            }

            var parsed = new MDToken(rawValue);
            if (parsed.Rid == 0)
                return false;

            switch (parsed.Table) {
            case Table.Method:
            case Table.MemberRef:
            case Table.MethodSpec:
                break;
            default:
                return false;
            }

            token = parsed;
            return true;
        }

        readonly struct ModuleCandidate {
            public ModuleCandidate(ModuleDef module, IDsDocument? document) {
                Module = module ?? throw new ArgumentNullException(nameof(module));
                Document = document;
            }

            public ModuleDef Module { get; }
            public IDsDocument? Document { get; }
        }

        sealed class TokenResolutionResult {
            public TokenResolutionResult(IMethod method, ModuleDef module, IDsDocument document) {
                Method = method ?? throw new ArgumentNullException(nameof(method));
                Module = module ?? throw new ArgumentNullException(nameof(module));
                Document = document ?? throw new ArgumentNullException(nameof(document));
            }

            public IMethod Method { get; }
            public ModuleDef Module { get; }
            public IDsDocument Document { get; }
        }

        sealed class TokenSearchResult : ViewModelBase, ISearchResult {
            readonly IMethod method;
            readonly IDsDocument document;
            readonly string nameText;
            readonly string locationText;
            readonly string toolTip;

            public TokenSearchResult(IMethod method, IDsDocument document, string tokenText, string moduleDisplayName) {
                this.method = method ?? throw new ArgumentNullException(nameof(method));
                this.document = document ?? throw new ArgumentNullException(nameof(document));
                ObjectImageReference = GetImageReference(method);
                LocationImageReference = default;
                nameText = method.FullName;
                locationText = string.Format(CultureInfo.CurrentCulture, "{0}  —  {1}", tokenText, moduleDisplayName);
                toolTip = string.Format(CultureInfo.CurrentCulture, "{0}{1}{2}", nameText, Environment.NewLine, locationText);
            }

            public object Object => method;
            public IDsDocument Document => document;
            public object? ObjectInfo => null;
            public object? Reference => method;
            public ImageReference ObjectImageReference { get; }
            public ImageReference LocationImageReference { get; }
            public object NameUI => nameText;
            public object? LocationUI => locationText;
            public object ToolTip => toolTip;

            public void RefreshUI() {
            }

            public int CompareTo(ISearchResult? other) {
                if (ReferenceEquals(this, other))
                    return 0;
                if (other is null)
                    return -1;
                if (other is TokenSearchResult result)
                    return StringComparer.CurrentCultureIgnoreCase.Compare(nameText, result.nameText);
                return -1;
            }

            static ImageReference GetImageReference(IMethod method) {
                if (method is MethodDef methodDef) {
                    if (methodDef.IsPublic || methodDef.IsFamilyOrAssembly)
                        return DsImages.MethodPublic;
                    if (methodDef.IsFamily)
                        return DsImages.MethodProtected;
                    if (methodDef.IsAssembly)
                        return DsImages.MethodInternal;
                    return DsImages.MethodPrivate;
                }

                if (method is MethodSpec)
                    return DsImages.MethodSealed;

                return DsImages.MethodShortcut;
            }
        }

#if DEBUG
        static void RunSelfTests() {
            Debug.Assert(TryParseMdToken("0x06000001", out var methodToken, out var moduleName) && methodToken.Table == Table.Method && methodToken.Rid == 1 && moduleName is null);
            Debug.Assert(TryParseMdToken("[TestModule]!0x0A000123", out var memberRefToken, out moduleName) && memberRefToken.Table == Table.MemberRef && memberRefToken.Rid == 0x0123 && moduleName == "TestModule");
            Debug.Assert(TryParseMdToken("721420659", out var methodSpecToken, out moduleName) && methodSpecToken.Table == Table.MethodSpec && methodSpecToken.Rid == 0x0173 && moduleName is null);
            Debug.Assert(!TryParseMdToken("0x02000001", out _, out _));
        }
#endif

        protected override string? Verify(string columnName) {
            if (columnName == nameof(SelectedItem) || columnName == nameof(SearchResult)) {
                if (SelectedItem is null && SearchResult is null)
                    return dnSpy_AsmEditor_Resources.PickMember_TypeMustBeSelected;
                if (SelectedDnlibObject is null)
                    return GetErrorMessage();
                return string.Empty;
            }
            return string.Empty;
        }

        string GetErrorMessage() => dnSpy_AsmEditor_Resources.PickMember_SelectCorrectNode;

        public override bool HasError {
            get {
                if (!string.IsNullOrEmpty(Verify(nameof(SelectedItem))))
                    return true;
                if (!string.IsNullOrEmpty(Verify(nameof(SearchResult))))
                    return true;

                return false;
            }
        }
    }

    sealed class SearchResult_Comparer : System.Collections.IComparer {
        public int Compare(object? x, object? y) {
            var a = x as ISearchResult;
            var b = y as ISearchResult;
            if (a is null)
                return 1;
            if (b is null)
                return -1;
            if (a == b)
                return 0;
            return a.CompareTo(b);
        }
    }
}
