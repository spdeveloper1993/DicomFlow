using DicomFlow.Forms;
using DicomFlow.Services;
using FellowOakDicom;

namespace DicomFlow;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Initialise fo-dicom services (network, codecs, logging).
        new DicomSetupBuilder()
            .RegisterServices(s => s.AddFellowOakDicom()
                .AddImageManager<FellowOakDicom.Imaging.RawImageManager>()
                // Native codecs: decode/transcode JPEG, JPEG-LS, JPEG 2000, RLE (for viewing and for PACS that need another syntax).
                .AddTranscoderManager<FellowOakDicom.Imaging.NativeCodec.NativeTranscoderManager>())
            .Build();

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
        {
            AppLog.Error("Unhandled error: " + e.Exception);
            MessageBox.Show(e.Exception.Message, "Dicom Flow - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        };

        AppLog.Info("Dicom Flow started.");
        // Optional: DicomFlow.exe "<folder>" loads that folder on startup.
        var startupFolder = args.FirstOrDefault(Directory.Exists);
        Application.Run(new MainForm(startupFolder));
    }
}
