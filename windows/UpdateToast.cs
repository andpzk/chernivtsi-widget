using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

[ComVisible(true)]
[Guid("00000001-0000-0000-C000-000000000046")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IUpdateToastFactory
{
    [PreserveSig] int CreateInstance(IntPtr outer, ref Guid interfaceId, out IntPtr instance);
    [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool locked);
}

[ComVisible(true)]
[Guid("53E31837-6600-4A81-9395-75CFFE746F94")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IUpdateToastActivation
{
    [PreserveSig] int Activate([MarshalAs(UnmanagedType.LPWStr)] string appId,
        [MarshalAs(UnmanagedType.LPWStr)] string argument, IntPtr input, uint count);
}

[ComVisible(true)]
[ClassInterface(ClassInterfaceType.None)]
public sealed class UpdateToast : IUpdateToastFactory, IUpdateToastActivation, IDisposable
{
    internal const string AppId = "Andpzk.Faza.Windows";
    private const string ToastTag = "faza-update";
    private const string ToastGroup = "releases";
    private static readonly Guid ClassId = new Guid("8e73cb38-e8f1-463d-873e-6e60a8edec5a");
    private readonly object gate = new object();
    private uint registration;
    private Guid token;
    private ActionRequest request;

    internal enum ActionRequest { None, Open, Update }

    [DllImport("ole32.dll")]
    private static extern int CoRegisterClassObject(ref Guid classId,
        [MarshalAs(UnmanagedType.Interface)] IUpdateToastFactory factory, uint context, uint flags, out uint cookie);

    [DllImport("ole32.dll")]
    private static extern int CoRevokeClassObject(uint cookie);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern void SHChangeNotify(uint eventId, uint flags, string path, IntPtr unused);

    internal static UpdateToast Register(string executable)
    {
        var toast = new UpdateToast();
        try
        {
            var clsid = ClassId.ToString("B");
            var command = '"' + executable + "\" --toast-activated";
            bool executableChanged;
            using (var server = Registry.CurrentUser.CreateSubKey(@"Software\Classes\CLSID\" + clsid + @"\LocalServer32"))
            {
                executableChanged = !string.Equals(server.GetValue(null) as string, command, StringComparison.OrdinalIgnoreCase);
                server.SetValue(null, command);
            }
            using (var identity = Registry.CurrentUser.CreateSubKey(@"Software\Classes\AppUserModelId\" + AppId))
            {
                identity.SetValue("DisplayName", "Фаза");
                identity.SetValue("CustomActivator", clsid);
            }
            RegisterShortcut(executable, executableChanged);
            Marshal.ThrowExceptionForHR(SetCurrentProcessExplicitAppUserModelID(AppId));
            var classId = ClassId;
            Marshal.ThrowExceptionForHR(CoRegisterClassObject(ref classId, toast, 4, 1, out toast.registration));
            return toast;
        }
        catch (Exception error)
        {
            if (!IsUnavailable(error)) throw;
            toast.Dispose();
            return null;
        }
    }

    private static void RegisterShortcut(string executable, bool executableChanged)
    {
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
        if (string.IsNullOrEmpty(programs)) throw new IOException("Start menu folder unavailable.");
        var shortcut = Path.Combine(programs, "Фаза (Windows).lnk");
        var existed = File.Exists(shortcut);
        if (existed && !executableChanged) return;

        var shellLinkId = new Guid("00021401-0000-0000-C000-000000000046");
        var link = Activator.CreateInstance(Type.GetTypeFromCLSID(shellLinkId));
        var appId = Marshal.StringToCoTaskMemUni(AppId);
        var activator = Marshal.AllocCoTaskMem(16);
        try
        {
            ((IShellLink)link).SetPath(executable);
            var store = (IPropertyStore)link;
            var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new PropertyValue { Type = 31, Value = appId }; // VT_LPWSTR
            store.SetValue(ref key, ref value);
            Marshal.StructureToPtr(ClassId, activator, false);
            key.Id = 26;
            value = new PropertyValue { Type = 72, Value = activator }; // VT_CLSID
            store.SetValue(ref key, ref value);
            store.Commit();
            ((IPersistFile)link).Save(shortcut, true);
        }
        finally
        {
            Marshal.FreeCoTaskMem(activator);
            Marshal.FreeCoTaskMem(appId);
            Marshal.ReleaseComObject(link);
        }
        // Notify Explorer about the new or updated shortcut before showing the toast.
        SHChangeNotify(existed ? 0x2000u : 0x2u, 0x1005, shortcut, IntPtr.Zero);
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath();
        void GetIDList();
        void SetIDList();
        void GetDescription();
        void SetDescription();
        void GetWorkingDirectory();
        void SetWorkingDirectory();
        void GetArguments();
        void SetArguments();
        void GetHotkey();
        void SetHotkey();
        void GetShowCmd();
        void SetShowCmd();
        void GetIconLocation();
        void SetIconLocation();
        void SetRelativePath();
        void Resolve();
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string path);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount();
        void GetAt();
        void GetValue();
        void SetValue(ref PropertyKey key, ref PropertyValue value);
        void Commit();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public int Id;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyValue
    {
        public ushort Type;
        private ushort reserved1, reserved2, reserved3;
        public IntPtr Value;
        private IntPtr unused;
    }

    internal bool Show(Version version)
    {
        var next = Guid.NewGuid();
        lock (gate) token = next;
        try
        {
            var notifier = ToastNotificationManager.CreateToastNotifier(AppId);
            var xml = new XmlDocument();
            xml.LoadXml(Payload(version, next));
            notifier.Show(new ToastNotification(xml)
            {
                Tag = ToastTag, Group = ToastGroup, ExpirationTime = DateTimeOffset.Now.AddDays(1)
            });
            return true;
        }
        catch (Exception error) { if (!IsUnavailable(error)) throw; }
        lock (gate) token = Guid.Empty;
        return false;
    }

    internal static string Payload(Version version, Guid token)
    {
        return "<toast launch=\"open\"><visual><binding template=\"ToastGeneric\">" +
            "<text>Фаза · доступна версія " + version + "</text>" +
            "<text>Онови віджет і продовжуй користуватися своєю групою.</text></binding></visual>" +
            "<actions><action content=\"Оновити\" activationType=\"foreground\" arguments=\"update:" +
            token.ToString("N") + "\"/></actions></toast>";
    }

    internal static bool MatchesUpdate(string appId, string argument, Guid token)
    {
        return token != Guid.Empty && appId == AppId && argument == "update:" + token.ToString("N");
    }

    int IUpdateToastActivation.Activate(string appId, string argument, IntPtr input, uint count)
    {
        lock (gate)
        {
            if (MatchesUpdate(appId, argument, token))
            {
                token = Guid.Empty;
                request = ActionRequest.Update;
            }
            else if (appId == AppId && argument == "open" && request == ActionRequest.None)
                request = ActionRequest.Open;
        }
        return 0;
    }

    internal ActionRequest TakeAction()
    {
        lock (gate)
        {
            var action = request;
            request = ActionRequest.None;
            return action;
        }
    }

    int IUpdateToastFactory.CreateInstance(IntPtr outer, ref Guid interfaceId, out IntPtr instance)
    {
        instance = IntPtr.Zero;
        if (outer != IntPtr.Zero) return unchecked((int)0x80040110);
        var self = Marshal.GetIUnknownForObject(this);
        try { return Marshal.QueryInterface(self, ref interfaceId, out instance); }
        finally { Marshal.Release(self); }
    }

    int IUpdateToastFactory.LockServer(bool locked) { return 0; }

    private static bool IsUnavailable(Exception error)
    {
        return error is ExternalException || error is SecurityException || error is UnauthorizedAccessException ||
            error is IOException || error is TypeLoadException || error is InvalidOperationException;
    }

    public void Dispose()
    {
        if (registration == 0) return;
        CoRevokeClassObject(registration);
        registration = 0;
        try { ToastNotificationManager.History.Remove(ToastTag, ToastGroup, AppId); }
        catch (Exception error) { if (!IsUnavailable(error)) throw; }
    }
}
