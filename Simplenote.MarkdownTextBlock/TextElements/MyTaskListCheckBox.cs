// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using Markdig.Extensions.TaskLists;
using Microsoft.UI.Xaml.Automation;

namespace CommunityToolkit.WinUI.Controls.TextElements;

internal class MyTaskListCheckBox : IAddChild
{
    private TaskList _taskList;
    public TextElement TextElement { get; private set; }

    public MyTaskListCheckBox(TaskList taskList, Renderers.WinUIRenderer renderer)
    {
        _taskList = taskList;
        var grid = new Grid();
        grid.Background = new SolidColorBrush(Colors.Transparent);
        int sourceIndex = taskList.Span.Start;
        grid.Width = 16;
        grid.Height = 16;
        grid.BorderThickness = new Thickness(1);
        grid.BorderBrush = new SolidColorBrush(Colors.Gray);
        FontIcon icon = new FontIcon();
        icon.FontSize = 16;
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Glyph = "";
        grid.Children.Add(taskList.Checked ? icon : new TextBlock());
        grid.Padding = new Thickness(0);
        grid.CornerRadius = new CornerRadius(2);

        // Simplenote: a button around the box, so it can be reached with Tab and ticked with Space or Enter
        var button = new TaskCheckBox
        {
            IsDone = taskList.Checked,
            Content = grid,
            Padding = new Thickness(0),
            MinWidth = 0,
            MinHeight = 0,
            BorderThickness = new Thickness(0),
            Background = new SolidColorBrush(Colors.Transparent),
            CornerRadius = new CornerRadius(2),
            Margin = new Thickness(2, 0, 2, 0),
        };
        CompositeTransform3D transform = new CompositeTransform3D();
        transform.TranslateY = 2;
        button.Transform3D = transform;
        AutomationProperties.SetName(button, renderer.Config.TaskLabel);
        button.Click += (_, _) => renderer.MarkdownTextBlock.RaiseTaskListItemToggled(sourceIndex, button.FocusState);
        renderer.TaskBoxes[sourceIndex] = button;

        var inlineUIContainer = new InlineUIContainer();
        inlineUIContainer.Child = button;
        TextElement = inlineUIContainer;
    }

    public void AddChild(IAddChild child)
    {
    }
}
