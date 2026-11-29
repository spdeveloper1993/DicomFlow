using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using FellowOakDicom;
using FellowOakDicom.Network;
using Microsoft.Extensions.Logging;

namespace DicomFlow.Services;

/// <summary>
/// Dicom Flow's own DICOM listener (Storage + Verification SCP) on the configured port / AE title.
/// - answers C-ECHO (connection test from the PACS);
/// - receives C-STORE only for studies a DICOM Transfer is currently retrieving with C-MOVE
///   (anything else is refused, so no unexpected images are written to this PC).
/// </summary>
public static class DicomListener
{
    private static IDicomServer? _server;
    private static int _port;
    private static string _ae = "";

    /// <summary>Studies currently being received (Study Instance UID -> receiver).</summary>
    private static readonly ConcurrentDictionary<string, StudyReceiver> Receivers = new();

    public static bool IsRunning => _server?.IsListening == true;

    /// <summary>Starts listening; returns an error message or null.</summary>
    public static string? Start(int port, string aeTitle)
    {
        Stop();
        try
        {
            DicomFlowScp.AETitle = aeTitle;
            _server = DicomServerFactory.Create<DicomFlowScp>(port);
            for (int i = 0; i < 20 && !_server.IsListening && _server.Exception == null; i++) Thread.Sleep(50);
            if (_server.Exception != null || !_server.IsListening)
            {
                var msg = _server.Exception?.Message ?? "not listening";
                Stop();
                AppLog.Error($"DICOM listener could not start on port {port}: {msg}");
                return msg;
            }
            _port = port;
            _ae = aeTitle;
            AppLog.Info($"DICOM listener started: AE '{aeTitle}', port {port}.");
            return null;
        }
        catch (Exception ex)
        {
            Stop();
            AppLog.Error($"DICOM listener could not start on port {port}: {ex.Message}");
            return ex.Message;
        }
    }

    /// <summary>Makes sure the listener runs with this port / AE title (used by C-MOVE transfers).</summary>
    public static string? EnsureRunning(int port, string aeTitle, out bool startedHere)
    {
        startedHere = false;
        if (IsRunning && _port == port && string.Equals(_ae, aeTitle, StringComparison.OrdinalIgnoreCase)) return null;
        var error = Start(port, aeTitle);
        startedHere = error == null;
        return error;
    }

    public static void Stop()
    {
        if (_server == null) return;
        try { _server.Dispose(); } catch { /* ignore */ }
        _server = null;
    }

    /// <summary>
    /// Accept incoming C-STORE for one study into <paramref name="folder"/> until the returned object is disposed.
    /// <paramref name="onFile"/> is called (on a network thread) after each stored instance.
    /// </summary>
    public static IDisposable ReceiveStudy(string studyInstanceUid, string folder, Action onFile)
    {
        var receiver = new StudyReceiver(studyInstanceUid, folder, onFile);
        Receivers[studyInstanceUid] = receiver;
        return receiver;
    }

    internal static StudyReceiver? FindReceiver(string studyInstanceUid) =>
        Receivers.TryGetValue(studyInstanceUid, out var r) ? r : null;

    internal static bool AnyReceiver => !Receivers.IsEmpty;

    internal sealed class StudyReceiver : IDisposable
    {
        public string StudyInstanceUid { get; }
        public string Folder { get; }
        private readonly Action _onFile;

        public StudyReceiver(string studyUid, string folder, Action onFile)
        {
            StudyInstanceUid = studyUid;
            Folder = folder;
            _onFile = onFile;
        }

        public void Stored() => _onFile();

        public void Dispose() => Receivers.TryRemove(new KeyValuePair<string, StudyReceiver>(StudyInstanceUid, this));
    }

    /// <summary>IPv4 addresses of this PC (to register Dicom Flow on the PACS).</summary>
    public static string LocalAddresses()
    {
        try
        {
            var ips = Dns.GetHostAddresses(Dns.GetHostName())
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString()).Distinct().ToList();
            return ips.Count > 0 ? string.Join(", ", ips) : "unknown";
        }
        catch
        {
            return "unknown";
        }
    }
}

/// <summary>Verification + Storage SCP addressed by Dicom Flow's AE title.</summary>
public class DicomFlowScp : DicomService, IDicomServiceProvider, IDicomCEchoProvider, IDicomCStoreProvider
{
    public static string AETitle { get; set; } = "DICOMFLOW";

    public DicomFlowScp(INetworkStream stream, Encoding fallbackEncoding, ILogger log, DicomServiceDependencies dependencies)
        : base(stream, fallbackEncoding, log, dependencies)
    {
    }

    public Task OnReceiveAssociationRequestAsync(DicomAssociation association)
    {
        if (!string.Equals(association.CalledAE?.Trim(), AETitle, StringComparison.OrdinalIgnoreCase))
        {
            AppLog.Warn($"Rejected association from '{association.CallingAE}' to unknown AE '{association.CalledAE}'.");
            return SendAssociationRejectAsync(DicomRejectResult.Permanent, DicomRejectSource.ServiceUser,
                DicomRejectReason.CalledAENotRecognized);
        }

        bool receiving = DicomListener.AnyReceiver;
        foreach (var pc in association.PresentationContexts)
        {
            if (pc.AbstractSyntax == DicomUID.Verification)
                pc.AcceptTransferSyntaxes(DicomTransferSyntax.ExplicitVRLittleEndian, DicomTransferSyntax.ImplicitVRLittleEndian);
            else if (receiving && IsStorageLike(pc.AbstractSyntax))
                pc.AcceptTransferSyntaxes(pc.GetTransferSyntaxes().ToArray()); // store exactly as sent
            else
                pc.SetResult(DicomPresentationContextResult.RejectAbstractSyntaxNotSupported);
        }
        return SendAssociationAcceptAsync(association);
    }

    /// <summary>
    /// Any object type a PACS may push during a C-MOVE: known storage classes (images, SR, KO, PDF, ...) and also
    /// unknown / vendor-private SOP classes - but not query/retrieve or other non-storage services.
    /// Which study may be stored is still checked per object (only studies a transfer is waiting for).
    /// </summary>
    private static bool IsStorageLike(DicomUID uid) =>
        uid.StorageCategory != DicomStorageCategory.None ||
        (uid.Type != DicomUidType.SOPClass || uid.Name.Contains("Storage", StringComparison.OrdinalIgnoreCase)) &&
        !uid.Name.Contains("Find", StringComparison.OrdinalIgnoreCase) && !uid.Name.Contains("Move", StringComparison.OrdinalIgnoreCase) &&
        !uid.Name.Contains("Get", StringComparison.Ordinal) && uid != DicomUID.Verification;

    public Task OnReceiveAssociationReleaseRequestAsync() => SendAssociationReleaseResponseAsync();

    public void OnReceiveAbort(DicomAbortSource source, DicomAbortReason reason) { }

    public void OnConnectionClosed(Exception exception) { }

    public Task<DicomCEchoResponse> OnCEchoRequestAsync(DicomCEchoRequest request)
    {
        AppLog.Info($"C-ECHO received from '{Association?.CallingAE}' - answered Success.");
        return Task.FromResult(new DicomCEchoResponse(request, DicomStatus.Success));
    }

    public async Task<DicomCStoreResponse> OnCStoreRequestAsync(DicomCStoreRequest request)
    {
        var studyUid = request.Dataset.GetSingleValueOrDefault(DicomTag.StudyInstanceUID, "");
        var receiver = DicomListener.FindReceiver(studyUid);
        if (receiver == null)
        {
            AppLog.Warn($"Refused C-STORE from '{Association?.CallingAE}' for study {studyUid}: no transfer is waiting for it.");
            return new DicomCStoreResponse(request, DicomStatus.ProcessingFailure);
        }
        try
        {
            var path = Path.Combine(receiver.Folder, request.SOPInstanceUID.UID + ".dcm");
            await request.File.SaveAsync(path);
            receiver.Stored();
            return new DicomCStoreResponse(request, DicomStatus.Success);
        }
        catch (Exception ex)
        {
            AppLog.Error($"Could not store received image {request.SOPInstanceUID.UID}: {ex.Message}");
            return new DicomCStoreResponse(request, DicomStatus.ProcessingFailure);
        }
    }

    public Task OnCStoreRequestExceptionAsync(string tempFileName, Exception e)
    {
        AppLog.Error($"Receiving an image failed: {e.Message}");
        return Task.CompletedTask;
    }
}
