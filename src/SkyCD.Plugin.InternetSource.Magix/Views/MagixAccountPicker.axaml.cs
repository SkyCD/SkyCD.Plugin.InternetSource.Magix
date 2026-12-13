using System;
using Avalonia.Controls;

namespace SkyCD.Plugin.InternetSource.Magix.Views;

internal sealed partial class MagixAccountPicker : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    public MagixAccountPicker() => InitializeComponent();
}
