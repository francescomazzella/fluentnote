using Microsoft.Windows.Widgets.Providers;
using Simplenote.Core.Widgets;
using Simplenote.WinUI.Services;
using System.Runtime.InteropServices;

namespace Simplenote.WinUI.Widgets
{
    /// <summary>What the Widgets Board calls when a widget is added, shown or clicked.</summary>
    public sealed partial class NoteWidgetProvider : IWidgetProvider, IWidgetProvider2
    {
        private const uint AnyProcess = uint.MaxValue;

        public void CreateWidget(WidgetContext widgetContext)
        {
            NoteWidgets.Update(widgetContext, null);
        }

        public void DeleteWidget(string widgetId, string customState)
        {
            if ((WidgetManager.GetDefault().GetWidgetIds() ?? []).All(id => id == widgetId))
            {
                WidgetServer.Stop();
            }
        }

        public void Activate(WidgetContext widgetContext)
        {
            NoteWidgets.Update(widgetContext, WidgetManager.GetDefault().GetWidgetInfo(widgetContext.Id)?.CustomState);
        }

        public void Deactivate(string widgetId)
        {
        }

        public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
        {
            Activate(contextChangedArgs.WidgetContext);
        }

        public void OnCustomizationRequested(WidgetCustomizationRequestedArgs customizationRequestedArgs)
        {
            NoteWidgets.Choose(customizationRequestedArgs.WidgetContext, customizationRequestedArgs.CustomState);
        }

        public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs)
        {
            switch (actionInvokedArgs.Verb)
            {
                case WidgetCards.OpenVerb:
                    // The click went to the Widgets Board, so Windows wouldn't let the app come in front of it. An empty
                    // mouse event makes this the process with the last input, which may let others take the foreground.
                    _ = SendInput(1, [default], Marshal.SizeOf<MouseInput>());
                    _ = AllowSetForegroundWindow(AnyProcess);
                    DeepLinkService.Launch(WidgetCards.ReadField(actionInvokedArgs.Data, WidgetCards.LinkField) ?? "open");
                    break;

                case WidgetCards.ChooseVerb:
                    NoteWidgets.Choose(actionInvokedArgs.WidgetContext, actionInvokedArgs.CustomState);
                    break;

                case WidgetCards.SaveVerb:
                    NoteWidgets.Update(actionInvokedArgs.WidgetContext, WidgetCards.ReadField(actionInvokedArgs.Data, WidgetCards.NoteField) ?? NoteWidgets.ChosenNote(actionInvokedArgs.CustomState));
                    break;
            }
        }

        [LibraryImport("user32.dll")]
        private static partial uint SendInput(uint count, [In] MouseInput[] inputs, int size);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool AllowSetForegroundWindow(uint processId);

        // INPUT with its MOUSEINPUT, the largest of its union; type 0 is a mouse event. The type is a uint, but the union
        // after it is aligned like a pointer, and SendInput does nothing when the size is wrong.
        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public nuint Type;
            public int X;
            public int Y;
            public uint Data;
            public uint Flags;
            public uint Time;
            public nuint ExtraInfo;
        }
    }
}
