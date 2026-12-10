using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace WindowFocus;

internal sealed partial class WorkspaceWindow
{
    internal static void ApplyIsolatedTheme(Window window,bool dark)
    {
        bool highContrast=SystemParameters.HighContrast;
        var resources=window.Resources;
        static Brush ColorBrush(string value)
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));brush.Freeze();return brush;
        }
        Brush Tone(string light,string night,Brush contrast)=>highContrast?contrast:ColorBrush(dark?night:light);
        resources["WorkspaceSurface"]=Tone("#FFFFFF","#20252C",SystemColors.WindowBrush);
        resources["WorkspaceMap"]=Tone("#E9EDF3","#151A20",SystemColors.WindowBrush);
        resources["WorkspaceZone"]=Tone("#DDE8F3","#344454",SystemColors.ControlBrush);
        resources["WorkspaceMuted"]=Tone("#4D596A","#B3BDC9",SystemColors.WindowTextBrush);
        resources["WorkspaceLine"]=Tone("#BCC7D3","#455260",SystemColors.WindowTextBrush);
        resources["WorkspaceAccent"]=Tone("#245DB5","#8DBBFF",SystemColors.HighlightBrush);
        resources["WorkspaceSelected"]=Tone("#DCEAFF","#344B69",SystemColors.ControlBrush);
        resources["WorkspaceHover"]=Tone("#EDF3FA","#313B47",SystemColors.ControlBrush);
        resources["WorkspaceText"]=Tone("#182435","#F0F4FA",SystemColors.WindowTextBrush);
        resources["WorkspacePrimary"]=Tone("#2159B2","#285EA9",SystemColors.HighlightBrush);
        resources["WorkspacePrimaryHover"]=Tone("#19488F","#3572C7",SystemColors.HighlightBrush);
        resources["WorkspacePrimaryText"]=highContrast?SystemColors.HighlightTextBrush:Brushes.White;
        window.Background=Tone("#F4F6F9","#151A20",SystemColors.WindowBrush);
        window.Foreground=(Brush)resources["WorkspaceText"];
        resources["WorkspaceTileLine"]=Tone("#7589A2","#8297AE",SystemColors.WindowTextBrush);
        resources["WorkspaceScrollThumb"]=Tone("#A2AFBF","#647487",SystemColors.WindowTextBrush);
        resources["WorkspaceScrollTrack"]=Tone("#E9EDF3","#20252C",SystemColors.ControlBrush);
        var styles=(ResourceDictionary)XamlReader.Parse("""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <Style x:Key="WorkspaceScrollBar" TargetType="ScrollBar">
  <Setter Property="OverridesDefaultStyle" Value="True"/><Setter Property="Background" Value="{DynamicResource WorkspaceScrollTrack}"/><Setter Property="Width" Value="12"/><Setter Property="MinWidth" Value="12"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollBar">
   <Border Background="{TemplateBinding Background}" CornerRadius="5">
    <Track x:Name="PART_Track" IsDirectionReversed="True" Orientation="{TemplateBinding Orientation}">
     <Track.DecreaseRepeatButton><RepeatButton x:Name="PageDecrease" Style="{x:Null}" Command="ScrollBar.PageUpCommand" Focusable="False"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>
     <Track.Thumb><Thumb x:Name="ScrollThumb" Style="{x:Null}" MinHeight="24" MinWidth="0" Background="{DynamicResource WorkspaceScrollThumb}"><Thumb.Template><ControlTemplate TargetType="Thumb"><Border Background="{TemplateBinding Background}" Margin="2" CornerRadius="4"/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
     <Track.IncreaseRepeatButton><RepeatButton x:Name="PageIncrease" Style="{x:Null}" Command="ScrollBar.PageDownCommand" Focusable="False"><RepeatButton.Template><ControlTemplate TargetType="RepeatButton"><Border Background="Transparent"/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>
    </Track>
   </Border>
   <ControlTemplate.Triggers><Trigger Property="Orientation" Value="Horizontal"><Setter TargetName="PART_Track" Property="IsDirectionReversed" Value="False"/><Setter TargetName="PageDecrease" Property="Command" Value="ScrollBar.PageLeftCommand"/><Setter TargetName="PageIncrease" Property="Command" Value="ScrollBar.PageRightCommand"/><Setter TargetName="ScrollThumb" Property="MinHeight" Value="0"/><Setter TargetName="ScrollThumb" Property="MinWidth" Value="24"/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
  <Style.Triggers><Trigger Property="Orientation" Value="Horizontal"><Setter Property="Height" Value="12"/><Setter Property="MinHeight" Value="12"/><Setter Property="Width" Value="Auto"/><Setter Property="MinWidth" Value="0"/></Trigger></Style.Triggers>
 </Style>
 <Style x:Key="WorkspaceScroll" TargetType="ScrollViewer">
  <Setter Property="OverridesDefaultStyle" Value="True"/><Setter Property="Background" Value="Transparent"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="Focusable" Value="False"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ScrollViewer">
   <Grid Background="{TemplateBinding Background}">
    <Grid.RowDefinitions><RowDefinition Height="*"/><RowDefinition Height="Auto"/></Grid.RowDefinitions>
    <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
    <ScrollContentPresenter x:Name="PART_ScrollContentPresenter" Grid.Row="0" Grid.Column="0" Content="{TemplateBinding Content}" ContentTemplate="{TemplateBinding ContentTemplate}" CanContentScroll="{TemplateBinding CanContentScroll}" Margin="{TemplateBinding Padding}" HorizontalAlignment="Stretch" VerticalAlignment="Stretch"/>
    <ScrollBar x:Name="PART_VerticalScrollBar" Style="{StaticResource WorkspaceScrollBar}" Grid.Column="1" Orientation="Vertical" Maximum="{TemplateBinding ScrollableHeight}" ViewportSize="{TemplateBinding ViewportHeight}" Value="{Binding VerticalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}" Visibility="{TemplateBinding ComputedVerticalScrollBarVisibility}"/>
    <ScrollBar x:Name="PART_HorizontalScrollBar" Style="{StaticResource WorkspaceScrollBar}" Grid.Row="1" Orientation="Horizontal" Maximum="{TemplateBinding ScrollableWidth}" ViewportSize="{TemplateBinding ViewportWidth}" Value="{Binding HorizontalOffset, RelativeSource={RelativeSource TemplatedParent}, Mode=OneWay}" Visibility="{TemplateBinding ComputedHorizontalScrollBarVisibility}"/>
   </Grid>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ScrollViewer" BasedOn="{StaticResource WorkspaceScroll}"/>
 <Style TargetType="TextBlock"/>
 <Style TargetType="Button">
  <Setter Property="OverridesDefaultStyle" Value="True"/>
  <Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/>
  <Setter Property="Background" Value="{DynamicResource WorkspaceSurface}"/>
  <Setter Property="BorderBrush" Value="{DynamicResource WorkspaceLine}"/>
  <Setter Property="BorderThickness" Value="1"/>
  <Setter Property="Padding" Value="10,6"/>
  <Setter Property="HorizontalContentAlignment" Value="Center"/>
  <Setter Property="VerticalContentAlignment" Value="Center"/>
  <Setter Property="Template">
   <Setter.Value>
    <ControlTemplate TargetType="Button">
     <Border x:Name="Chrome" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="5">
      <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" RecognizesAccessKey="True" TextElement.Foreground="{TemplateBinding Foreground}"/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Chrome" Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/><Setter TargetName="Chrome" Property="BorderThickness" Value="2"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Chrome" Property="Opacity" Value=".48"/></Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate>
   </Setter.Value>
  </Setter>
  <Style.Triggers>
   <Trigger Property="IsMouseOver" Value="True"><Setter Property="Background" Value="{DynamicResource WorkspaceHover}"/></Trigger>
   <Trigger Property="IsPressed" Value="True"><Setter Property="Background" Value="{DynamicResource WorkspaceSelected}"/></Trigger>
  </Style.Triggers>
 </Style>
 <Style x:Key="WorkspacePrimaryButton" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}">
  <Setter Property="Foreground" Value="{DynamicResource WorkspacePrimaryText}"/><Setter Property="Background" Value="{DynamicResource WorkspacePrimary}"/><Setter Property="BorderBrush" Value="{DynamicResource WorkspacePrimary}"/><Setter Property="FontWeight" Value="SemiBold"/>
  <Style.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter Property="Background" Value="{DynamicResource WorkspacePrimaryHover}"/></Trigger><Trigger Property="IsPressed" Value="True"><Setter Property="Background" Value="{DynamicResource WorkspacePrimaryHover}"/></Trigger></Style.Triggers>
 </Style>
 <Style x:Key="WorkspaceQuietButton" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}"><Setter Property="Background" Value="Transparent"/><Setter Property="BorderBrush" Value="Transparent"/></Style>
 <Style x:Key="WorkspaceSelectedButton" TargetType="Button" BasedOn="{StaticResource {x:Type Button}}"><Setter Property="Background" Value="{DynamicResource WorkspaceSelected}"/><Setter Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/><Setter Property="FontWeight" Value="SemiBold"/></Style>
 <Style TargetType="ListBox">
  <Setter Property="OverridesDefaultStyle" Value="True"/>
  <Setter Property="Background" Value="{DynamicResource WorkspaceSurface}"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="BorderThickness" Value="0"/><Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/><Setter Property="ScrollViewer.VerticalScrollBarVisibility" Value="Auto"/><Setter Property="HorizontalContentAlignment" Value="Stretch"/>
  <Setter Property="ScrollViewer.CanContentScroll" Value="False"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ListBox">
   <Border x:Name="ListSurface" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="{TemplateBinding BorderThickness}" CornerRadius="5" ClipToBounds="True">
    <ScrollViewer x:Name="InventoryScroll" Style="{StaticResource WorkspaceScroll}" HorizontalScrollBarVisibility="Disabled" VerticalScrollBarVisibility="Auto" CanContentScroll="False" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Top" Focusable="False"><ItemsPresenter/></ScrollViewer>
   </Border>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ListBoxItem">
  <Setter Property="OverridesDefaultStyle" Value="True"/>
  <Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="HorizontalContentAlignment" Value="Stretch"/><Setter Property="Padding" Value="8,7"/><Setter Property="Margin" Value="0,1,0,1"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ListBoxItem">
   <Border x:Name="Chrome" Background="Transparent" BorderBrush="Transparent" BorderThickness="1" CornerRadius="5" Padding="{TemplateBinding Padding}"><ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/></Border>
   <ControlTemplate.Triggers>
    <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Chrome" Property="Background" Value="{DynamicResource WorkspaceHover}"/></Trigger>
    <Trigger Property="IsSelected" Value="True"><Setter TargetName="Chrome" Property="Background" Value="{DynamicResource WorkspaceSelected}"/><Setter TargetName="Chrome" Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/></Trigger>
    <Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="Chrome" Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter TargetName="Chrome" Property="Opacity" Value=".48"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ComboBox">
  <Setter Property="OverridesDefaultStyle" Value="True"/>
  <Setter Property="Background" Value="{DynamicResource WorkspaceSurface}"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="BorderBrush" Value="{DynamicResource WorkspaceLine}"/><Setter Property="Padding" Value="9,5"/><Setter Property="MinHeight" Value="32"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBox">
   <Grid>
    <ToggleButton x:Name="DropToggle" Style="{x:Null}" OverridesDefaultStyle="True" Focusable="False" HorizontalAlignment="Stretch" VerticalAlignment="Stretch" ClickMode="Press" IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" Foreground="{TemplateBinding Foreground}">
     <ToggleButton.Template><ControlTemplate TargetType="ToggleButton"><Border x:Name="ToggleChrome" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="5"><Grid><Path Data="M 0 0 L 4 4 L 8 0" Width="9" Height="5" Stretch="Fill" Stroke="{TemplateBinding Foreground}" StrokeThickness="1.5" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,12,0"/></Grid></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="ToggleChrome" Property="Background" Value="{DynamicResource WorkspaceHover}"/></Trigger><Trigger Property="IsChecked" Value="True"><Setter TargetName="ToggleChrome" Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
    </ToggleButton>
    <ContentPresenter IsHitTestVisible="False" TextElement.Foreground="{TemplateBinding Foreground}" Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}" ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}" ContentStringFormat="{TemplateBinding SelectionBoxItemStringFormat}" HorizontalAlignment="Stretch" VerticalAlignment="Center" Margin="10,4,30,4"/>
    <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" PlacementTarget="{Binding RelativeSource={RelativeSource TemplatedParent}}" AllowsTransparency="True" Focusable="False" PopupAnimation="None">
     <Border x:Name="DropSurface" Background="{DynamicResource WorkspaceSurface}" BorderBrush="{DynamicResource WorkspaceLine}" BorderThickness="1" CornerRadius="5" Width="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}" MaxHeight="{TemplateBinding MaxDropDownHeight}" Padding="4">
      <ScrollViewer Style="{StaticResource WorkspaceScroll}" VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" HorizontalContentAlignment="Stretch" VerticalContentAlignment="Top"><ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained"/></ScrollViewer>
     </Border>
    </Popup>
   </Grid>
   <ControlTemplate.Triggers>
    <Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="DropToggle" Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".48"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ToolTip">
  <Setter Property="OverridesDefaultStyle" Value="True"/><Setter Property="Background" Value="{DynamicResource WorkspaceSurface}"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="BorderBrush" Value="{DynamicResource WorkspaceLine}"/><Setter Property="Padding" Value="9"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ToolTip"><Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="5" Padding="{TemplateBinding Padding}"><ContentPresenter TextElement.Foreground="{TemplateBinding Foreground}"/></Border></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ContextMenu">
  <Setter Property="OverridesDefaultStyle" Value="True"/><Setter Property="Background" Value="{DynamicResource WorkspaceSurface}"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="BorderBrush" Value="{DynamicResource WorkspaceLine}"/><Setter Property="Padding" Value="5"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ContextMenu"><Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="6" Padding="{TemplateBinding Padding}"><ItemsPresenter KeyboardNavigation.DirectionalNavigation="Cycle"/></Border></ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="MenuItem">
  <Setter Property="OverridesDefaultStyle" Value="True"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="Padding" Value="12,7"/><Setter Property="MinWidth" Value="180"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="MenuItem">
   <Border x:Name="MenuChrome" Background="Transparent" Padding="{TemplateBinding Padding}" CornerRadius="4"><ContentPresenter ContentSource="Header" RecognizesAccessKey="True" TextElement.Foreground="{TemplateBinding Foreground}"/></Border>
   <ControlTemplate.Triggers><Trigger Property="IsHighlighted" Value="True"><Setter TargetName="MenuChrome" Property="Background" Value="{DynamicResource WorkspaceHover}"/></Trigger><Trigger Property="IsEnabled" Value="False"><Setter TargetName="MenuChrome" Property="Opacity" Value=".48"/></Trigger></ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ComboBoxItem">
  <Setter Property="OverridesDefaultStyle" Value="True"/>
  <Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="Padding" Value="8,6"/><Setter Property="HorizontalContentAlignment" Value="Stretch"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBoxItem">
   <Border x:Name="Chrome" Background="Transparent" CornerRadius="4" Padding="{TemplateBinding Padding}"><ContentPresenter/></Border>
   <ControlTemplate.Triggers>
    <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="Chrome" Property="Background" Value="{DynamicResource WorkspaceHover}"/></Trigger>
    <Trigger Property="IsSelected" Value="True"><Setter TargetName="Chrome" Property="Background" Value="{DynamicResource WorkspaceSelected}"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
</ResourceDictionary>
""");
        // Preserve the dictionary as a scope for StaticResource references inside templates.
        for(int i=resources.MergedDictionaries.Count-1;i>=0;i--)
            if(resources.MergedDictionaries[i].Contains("WorkspaceScroll"))resources.MergedDictionaries.RemoveAt(i);
        resources.MergedDictionaries.Add(styles);
        foreach(System.Collections.DictionaryEntry entry in styles)resources[entry.Key]=entry.Value;
    }
    private void OwnStyle(FrameworkElement element,object key)=>element.SetResourceReference(StyleProperty,key);
    private void CopyPopupColors(FrameworkElement popup)
    {
        foreach(var key in new[]{"WorkspaceSurface","WorkspaceLine","WorkspaceText","WorkspaceHover","WorkspaceAccent","WorkspaceSelected","WorkspaceScrollThumb","WorkspaceScrollTrack"})
            popup.Resources[key]=Resources[key];
    }
    private ToolTip TileTip(string text)
    {
        var tip=new ToolTip{Style=(Style)Resources[typeof(ToolTip)]};
        CopyPopupColors(tip);
        tip.Content=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,MaxWidth=340,Foreground=(Brush)Resources["WorkspaceText"]};
        return tip;
    }
}
