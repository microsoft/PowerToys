// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PowerToys.ProtectedStorage;
using WorkspacesCsharpLibrary.Data;
using WorkspacesEditor.Models;
using WorkspacesEditor.Utils;

namespace WorkspacesEditor.UnitTests;

internal sealed class ProtectedWorkspaceStore : IProtectedStoreClient, ILegacyWorkspaceSource
{
    private readonly Guid _epoch = Guid.NewGuid();
    private ulong _sequence = 1;
    private JsonElement? _source;
    private Guid? _initialization;
    private WriteResult _receipt;

    internal byte[] Bytes { get; set; } = WorkspacesValidator.Serialize([]);

    internal bool Initialized { get; set; } = true;

    internal bool SourceDeleted { get; set; } = true;

    internal bool CleanupAcknowledged { get; private set; }

    internal string Failure { get; set; }

    internal bool LoseResponse { get; set; }

    internal bool QueryUnavailable { get; set; }

    internal int Writes { get; private set; }

    internal int Queries { get; private set; }

    internal Func<Task> BeforeWriteAsync { get; set; }

    internal Func<Task> BeforePreviewReadAsync { get; set; }

    internal Func<Task> BeforeReadAsync { get; set; }

    internal Dictionary<Guid, ProjectWrapper> Previews { get; } = [];

    internal List<Guid> Released { get; } = [];

    internal WorkspacesRepository Repository => new(this, this);

    internal void SetProjects(params Project[] projects) => SetRows(projects.Select(WorkspacesEditorIO.ToWrapper).ToArray());

    internal void SetRows(params ProjectWrapper[] projects)
    {
        Bytes = WorkspacesValidator.Serialize(projects);
        _sequence++;
    }

    internal List<ProjectWrapper> Projects => WorkspacesValidator.Parse(Bytes);

    internal Guid Capture(ProjectWrapper project)
    {
        Guid id = Guid.NewGuid();
        Previews.Add(id, project);
        return id;
    }

    internal static Project Project(string name, long created = 0, long launched = 0, params string[] applications)
    {
        var wrapper = WorkspacesEditorIO.ToWrapper(TestHelpers.CreateProject(name, created, launched, applications.Length == 0 ? ["App"] : applications));
        var rectangle = new MonitorConfigurationWrapper.MonitorRectWrapper { Width = 1920, Height = 1080 };
        wrapper.MonitorConfiguration = [new MonitorConfigurationWrapper { Id = "screen", InstanceId = "screen", Dpi = 96, MonitorNumber = 1, MonitorRectDpiAware = rectangle, MonitorRectDpiUnaware = rectangle }];
        for (int i = 0; i < wrapper.Applications.Count; i++)
        {
            var app = wrapper.Applications[i];
            app.Monitor = 1;
            app.Version = string.Empty;
            wrapper.Applications[i] = app;
        }

        return new Project(wrapper);
    }

    public Task<StorageCapabilities> GetCapabilitiesAsync(CancellationToken cancellationToken = default)
    {
        if (Failure != null)
        {
            throw new ProtectedStorageException(Failure);
        }

        return Task.FromResult(new StorageCapabilities(1, 0, PipeProtocol.MaximumBlob, PipeProtocol.MaximumMetadata, ProtectedStoreClient.ReleaseVersion, false, false, new HashSet<string> { "cas", "write-query", "source-receipt", "transient", "transient-cas", "purge-suppression" }));
    }

    public Task<TargetInfo> GetStateAsync(string target, CancellationToken cancellationToken = default) =>
        Task.FromResult(new TargetInfo(Initialized ? "Initialized" : "Uninitialized", Initialized ? new Revision(_epoch, _sequence) : null, _source, CleanupAcknowledged, _initialization, false));

    public async Task<BlobValue> GetBlobAsync(string target, CancellationToken cancellationToken = default)
    {
        if (BeforeReadAsync != null)
        {
            await BeforeReadAsync();
        }

        return new BlobValue(new Revision(_epoch, _sequence), WorkspacesRepository.ContentSchema, Bytes);
    }

    public async Task<WriteResult> PutBlobAsync(WriteRequest request, CancellationToken cancellationToken = default)
    {
        if (BeforeWriteAsync != null)
        {
            await BeforeWriteAsync();
        }

        if (request.Expected != null && request.Expected != new Revision(_epoch, _sequence))
        {
            throw new ProtectedStorageException("RevisionConflict");
        }

        if (request.Expected == null)
        {
            if (Initialized)
            {
                throw new ProtectedStorageException("AlreadyInitialized");
            }

            _source = request.MigrationSource;
            _initialization = request.OperationId;
        }

        Writes++;
        Initialized = true;
        Bytes = request.Bytes;
        _receipt = new WriteResult(request.OperationId, new Revision(_epoch, ++_sequence), "Committed");
        if (LoseResponse)
        {
            throw new ProtectedStorageException("OutcomeUnknown", request.OperationId);
        }

        return _receipt;
    }

    public Task<WriteResult> QueryWriteAsync(string target, Guid operationId, CancellationToken cancellationToken = default)
    {
        Queries++;
        if (QueryUnavailable)
        {
            throw new ProtectedStorageException("OutcomeUnknown", operationId);
        }

        return Task.FromResult(_receipt);
    }

    public Task AcknowledgeSourceCleanupAsync(string target, Guid operationId, CancellationToken cancellationToken = default)
    {
        CleanupAcknowledged = true;
        return Task.CompletedTask;
    }

    public Task<Guid> CreateTransientAsync(string target, Guid operationId, byte[] bytes, string contentSchema, CancellationToken cancellationToken = default) =>
        Task.FromResult(Capture(WorkspacesValidator.Parse(bytes, preview: true).Single()));

    public async Task<BlobValue> GetTransientAsync(string target, Guid id, CancellationToken cancellationToken = default)
    {
        if (BeforePreviewReadAsync != null)
        {
            await BeforePreviewReadAsync();
        }

        if (!Previews.TryGetValue(id, out var project))
        {
            throw new ProtectedStorageException("NotFound");
        }

        return new BlobValue(new Revision(id, 1), WorkspacesRepository.ContentSchema, WorkspacesValidator.Serialize([project], preview: true));
    }

    public Task<WriteResult> UpdateTransientAsync(string target, Guid id, Guid operationId, Revision expected, byte[] bytes, string contentSchema, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Editor previews are immutable, operation-local launch inputs.");

    public Task DeleteTransientAsync(string target, Guid id, CancellationToken cancellationToken = default)
    {
        Previews.Remove(id);
        Released.Add(id);
        return Task.CompletedTask;
    }

    public LegacyWorkspaceSnapshot OpenStableSnapshot(Guid migrationId) =>
        new(Bytes, JsonSerializer.Serialize(new { MigrationId = migrationId }));

    public bool DeleteIfUnchanged(string receipt) => SourceDeleted;
}
