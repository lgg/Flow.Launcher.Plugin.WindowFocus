using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace WindowFocus;

internal sealed partial class WorkspaceWindow
{
    private void ApplyWorkspaceTheme()
    {
        static Brush ColorBrush(string value)
        {
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));brush.Freeze();return brush;
        }
        Brush Tone(string light,string night,Brush contrast)=>highContrast?contrast:ColorBrush(dark?night:light);
        Resources["WorkspaceSurface"]=Tone("#FFFFFF","#20252C",SystemColors.WindowBrush);
        Resources["WorkspaceMap"]=Tone("#E9EDF3","#151A20",SystemColors.WindowBrush);
        Resources["WorkspaceZone"]=Tone("#DDE8F3","#344454",SystemColors.ControlBrush);
        Resources["WorkspaceMuted"]=Tone("#4D596A","#B3BDC9",SystemColors.WindowTextBrush);
        Resources["WorkspaceLine"]=Tone("#BCC7D3","#455260",SystemColors.WindowTextBrush);
        Resources["WorkspaceAccent"]=Tone("#245DB5","#8DBBFF",SystemColors.HighlightBrush);
        Resources["WorkspaceSelected"]=Tone("#DCEAFF","#344B69",SystemColors.ControlBrush);
        Resources["WorkspaceHover"]=Tone("#EDF3FA","#313B47",SystemColors.ControlBrush);
        Resources["WorkspaceText"]=Tone("#182435","#F0F4FA",SystemColors.WindowTextBrush);
        Resources["WorkspacePrimary"]=Tone("#2159B2","#285EA9",SystemColors.HighlightBrush);
        Resources["WorkspacePrimaryHover"]=Tone("#19488F","#3572C7",SystemColors.HighlightBrush);
        Resources["WorkspacePrimaryText"]=highContrast?SystemColors.HighlightTextBrush:Brushes.White;
        Background=Tone("#F4F6F9","#151A20",SystemColors.WindowBrush);
        Foreground=(Brush)Resources["WorkspaceText"];
        var styles=(ResourceDictionary)XamlReader.Parse("""
<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
 <Style TargetType="TextBlock">
  <Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/>
 </Style>
 <Style TargetType="Button">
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
      <ContentPresenter Margin="{TemplateBinding Padding}" HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" RecognizesAccessKey="True"/>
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
  <Setter Property="Background" Value="Transparent"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="BorderThickness" Value="0"/><Setter Property="ScrollViewer.HorizontalScrollBarVisibility" Value="Disabled"/><Setter Property="ScrollViewer.VerticalScrollBarVisibility" Value="Auto"/><Setter Property="HorizontalContentAlignment" Value="Stretch"/>
 </Style>
 <Style TargetType="ListBoxItem">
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
  <Setter Property="Background" Value="{DynamicResource WorkspaceSurface}"/><Setter Property="Foreground" Value="{DynamicResource WorkspaceText}"/><Setter Property="BorderBrush" Value="{DynamicResource WorkspaceLine}"/><Setter Property="Padding" Value="9,5"/><Setter Property="MinHeight" Value="32"/>
  <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="ComboBox">
   <Grid>
    <ToggleButton x:Name="DropToggle" Focusable="False" ClickMode="Press" IsChecked="{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" Foreground="{TemplateBinding Foreground}">
     <ToggleButton.Template><ControlTemplate TargetType="ToggleButton"><Border x:Name="ToggleChrome" Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="5"><Path Data="M 0 0 L 4 4 L 8 0" Stroke="{TemplateBinding Foreground}" StrokeThickness="1.5" HorizontalAlignment="Right" VerticalAlignment="Center" Margin="0,0,11,0"/></Border><ControlTemplate.Triggers><Trigger Property="IsMouseOver" Value="True"><Setter TargetName="ToggleChrome" Property="Background" Value="{DynamicResource WorkspaceHover}"/></Trigger><Trigger Property="IsChecked" Value="True"><Setter TargetName="ToggleChrome" Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/></Trigger></ControlTemplate.Triggers></ControlTemplate></ToggleButton.Template>
    </ToggleButton>
    <ContentPresenter IsHitTestVisible="False" Content="{TemplateBinding SelectionBoxItem}" ContentTemplate="{TemplateBinding SelectionBoxItemTemplate}" ContentTemplateSelector="{TemplateBinding ItemTemplateSelector}" ContentStringFormat="{TemplateBinding SelectionBoxItemStringFormat}" HorizontalAlignment="Stretch" VerticalAlignment="Center" Margin="10,4,30,4"/>
    <Popup x:Name="PART_Popup" IsOpen="{TemplateBinding IsDropDownOpen}" Placement="Bottom" AllowsTransparency="True" Focusable="False" PopupAnimation="None">
     <Border Background="{DynamicResource WorkspaceSurface}" BorderBrush="{DynamicResource WorkspaceLine}" BorderThickness="1" CornerRadius="5" MinWidth="{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}" MaxHeight="{TemplateBinding MaxDropDownHeight}" Padding="4">
      <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled"><ItemsPresenter KeyboardNavigation.DirectionalNavigation="Contained"/></ScrollViewer>
     </Border>
    </Popup>
   </Grid>
   <ControlTemplate.Triggers>
    <Trigger Property="IsKeyboardFocusWithin" Value="True"><Setter TargetName="DropToggle" Property="BorderBrush" Value="{DynamicResource WorkspaceAccent}"/></Trigger>
    <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value=".48"/></Trigger>
   </ControlTemplate.Triggers>
  </ControlTemplate></Setter.Value></Setter>
 </Style>
 <Style TargetType="ComboBoxItem">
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
        foreach(System.Collections.DictionaryEntry entry in styles)Resources[entry.Key]=entry.Value;
    }
}
