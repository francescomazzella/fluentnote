using Microsoft.Windows.Widgets.Providers;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using WinRT;

namespace Simplenote.WinUI.Widgets
{
    /// <summary>The process Windows starts for the widgets: the app's program, with no window, answering COM calls.</summary>
    public static partial class WidgetServer
    {
        /// <summary>Given by Windows on the command line, as Package.appxmanifest asks.</summary>
        public const string Argument = "--widgets";

        private const uint LocalServer = 0x4;
        private const uint MultipleUse = 0x1;
        private const int NoAggregation = unchecked((int)0x80040110);

        /// <summary>Also in Package.appxmanifest.</summary>
        private static readonly Guid _classId = new("6D2B1C0E-3B7A-4C53-9A5E-7E0F4B8D21A6");

        private static readonly ManualResetEvent _stopped = new(false);

        public static void Run()
        {
            // Not on Main's thread, which is STA: calls to objects made there would wait for a message loop it doesn't have
            Thread server = new(Serve);
            server.SetApartmentState(ApartmentState.MTA);
            server.Start();
            server.Join();
        }

        public static void Stop()
        {
            _ = _stopped.Set();
        }

        private static void Serve()
        {
            IntPtr factory = new StrategyBasedComWrappers().GetOrCreateComInterfaceForObject(new ProviderFactory(), CreateComInterfaceFlags.None);
            Marshal.ThrowExceptionForHR(CoRegisterClassObject(_classId, factory, LocalServer, MultipleUse, out uint cookie));
            _ = _stopped.WaitOne();
            _ = CoRevokeClassObject(cookie);
        }

        [LibraryImport("ole32.dll")]
        private static partial int CoRegisterClassObject(in Guid classId, IntPtr factory, uint context, uint flags, out uint cookie);

        [LibraryImport("ole32.dll")]
        private static partial int CoRevokeClassObject(uint cookie);

        [GeneratedComInterface]
        [Guid("00000001-0000-0000-C000-000000000046")]
        internal partial interface IClassFactory
        {
            [PreserveSig]
            int CreateInstance(IntPtr outer, in Guid interfaceId, out IntPtr instance);

            [PreserveSig]
            int LockServer([MarshalAs(UnmanagedType.Bool)] bool doLock);
        }

        [GeneratedComClass]
        internal sealed partial class ProviderFactory : IClassFactory
        {
            private readonly NoteWidgetProvider _provider = new();

            public int CreateInstance(IntPtr outer, in Guid interfaceId, out IntPtr instance)
            {
                instance = IntPtr.Zero;
                if (outer != IntPtr.Zero)
                {
                    return NoAggregation;
                }

                IntPtr provider = MarshalInspectable<IWidgetProvider>.FromManaged(_provider);
                try
                {
                    return Marshal.QueryInterface(provider, in interfaceId, out instance);
                }
                finally
                {
                    _ = Marshal.Release(provider);
                }
            }

            public int LockServer(bool doLock)
            {
                return 0;
            }
        }
    }
}
