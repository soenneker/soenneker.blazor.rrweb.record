using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.JSInterop;
using Soenneker.Asyncs.Initializers;
using Soenneker.Atomics.ValueBools;
using Soenneker.Blazor.Utils.ModuleImport.Abstract;
using Soenneker.Blazor.Utils.ResourceLoader.Abstract;
using Soenneker.Blazor.Rrweb.Record.Abstract;
using Soenneker.Blazor.Rrweb.Record.Configuration;

namespace Soenneker.Blazor.Rrweb.Record;

public sealed class RrwebRecordInterop : IRrwebRecordInterop
{
    private static readonly RrwebRecordOptions _defaults = new();
    private static readonly string _defaultJson = JsonSerializer.Serialize(_defaults, LibraryJsonContext.Default.RrwebRecordOptions);
    private static readonly object _true = true;
    private static readonly object _false = false;

    private const string _modulePath = "./_content/Soenneker.Blazor.Rrweb.Record/js/rrwebrecordinterop.min.js";
    private readonly IResourceLoader _resourceLoader;
    private readonly IModuleImportUtil _moduleImportUtil;
    private readonly AsyncInitializer<bool> _initializer;
    private IJSObjectReference? _interop;
    private ValueAtomicBool _disposed;

    public RrwebRecordInterop(IResourceLoader resourceLoader, IModuleImportUtil moduleImportUtil)
    {
        _resourceLoader = resourceLoader;
        _moduleImportUtil = moduleImportUtil;
        _initializer = new AsyncInitializer<bool>(InitializeResources);
    }

    private async ValueTask InitializeResources(bool useCdn, CancellationToken cancellationToken)
    {
        await _resourceLoader.LoadScriptAndWaitForVariable(useCdn
                ? "https://cdn.jsdelivr.net/npm/@rrweb/record@2.1.7/dist/record.umd.min.cjs"
                : "_content/Soenneker.Blazor.Rrweb.Record/js/rrweb-record.min.js",
            "rrwebRecord", useCdn ? "sha384-IpxzJjdtg6YdkOPtTQCrD+rvnylSZAVqNCrgLDEjBav6r5bDRY+SfA3OExSLSojq" : null, cancellationToken: cancellationToken);
        IJSObjectReference module = await _moduleImportUtil.GetContentModuleReference(_modulePath, cancellationToken);
        _interop = await module.InvokeAsync<IJSObjectReference>("createInterop", cancellationToken);
    }

    public ValueTask Initialize(bool useCdn = true, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed.Value, this);
        return _initializer.Init(useCdn, cancellationToken);
    }

    public async ValueTask Start(RrwebRecordOptions? options = null, bool useCdn = true, CancellationToken cancellationToken = default)
    {
        options ??= _defaults;
        if (options.CheckoutEveryNth is <= 0 || options.CheckoutEveryNms is <= 0)
            throw new ArgumentOutOfRangeException(nameof(options), "Checkout intervals must be positive.");
        await Initialize(useCdn, cancellationToken);
        await InvokeVoid("start", cancellationToken, ReferenceEquals(options, _defaults) ? _defaultJson : JsonSerializer.Serialize(options, LibraryJsonContext.Default.RrwebRecordOptions));
    }

    public ValueTask Stop(CancellationToken cancellationToken = default) => InvokeVoid("stop", cancellationToken);

    public async ValueTask<JsonElement[]> GetEvents(bool clear = false, CancellationToken cancellationToken = default)
    {
        string json = await Invoke<string>("getEvents", cancellationToken, clear ? _true : _false);
        return JsonSerializer.Deserialize(json, LibraryJsonContext.Default.JsonElementArray)!;
    }

    public ValueTask<bool> IsRecording(CancellationToken cancellationToken = default) => Invoke<bool>("isRecording", cancellationToken);

    public ValueTask AddCustomEvent(string tag, JsonElement payload, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        return InvokeVoid("addCustomEvent", cancellationToken, tag, payload);
    }

    public ValueTask TakeFullSnapshot(bool isCheckout = false, CancellationToken cancellationToken = default)
        => InvokeVoid("takeFullSnapshot", cancellationToken, isCheckout ? _true : _false);

    private ValueTask InvokeVoid(string method, CancellationToken cancellationToken, params object?[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed.Value, this);
        if (_interop is null)
            throw new InvalidOperationException("Initialize must be called before this operation.");
        return _interop.InvokeVoidAsync(method, cancellationToken, args);
    }

    private ValueTask<T> Invoke<T>(string method, CancellationToken cancellationToken, params object?[] args)
    {
        ObjectDisposedException.ThrowIf(_disposed.Value, this);
        if (_interop is null)
            throw new InvalidOperationException("Initialize must be called before this operation.");
        return _interop.InvokeAsync<T>(method, cancellationToken, args);
    }

    public async ValueTask DisposeAsync()
    {
        if (!_disposed.CompareAndSet(false, true))
            return;
        await _initializer.DisposeAsync();
        try
        {
            if (_interop is not null)
            {
                try { await _interop.InvokeVoidAsync("dispose"); }
                finally { await _interop.DisposeAsync(); }
            }
        }
        catch (JSDisconnectedException) { }
        // The module import service owns its shared cached module reference.
    }
}
