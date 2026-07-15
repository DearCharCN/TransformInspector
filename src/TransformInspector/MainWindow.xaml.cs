using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Shapes;
using System.Windows.Threading;
using TransformInspector.Models;
using TransformInspector.Rendering;
using TransformInspector.Services;

namespace TransformInspector;

public partial class MainWindow : Window
{
    private const double EndpointHitRadius = 22.0;

    private enum EndpointEditorTarget
    {
        None,
        Vector,
        RotationStartEdge,
        RotationEndEdge,
        RotationAxis
    }

    private static readonly Color XAxisColor = Color.FromRgb(229, 72, 77);
    private static readonly Color YAxisColor = Color.FromRgb(47, 158, 100);
    private static readonly Color ZAxisColor = Color.FromRgb(57, 115, 230);
    private static readonly Color VectorColor = Colors.White;
    private static readonly Color OriginMarkerColor = Color.FromRgb(230, 235, 247);

    private readonly ConfigService _configService = new();
    private readonly ObservableCollection<DisplayStrategyViewModel> _strategies = [];
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _endpointEditorHideTimer;

    private AppConfig _config = new();
    private Vector3D _direction = new(1, 0, 0);
    private bool _isInitialized;
    private bool _isCameraDragging;
    private bool _isVectorDragging;
    private bool _isVectorHandleHovered;
    private bool _isSynchronizingVectorInputs;
    private bool _isSynchronizingEndpointEditor;
    private bool _isEndpointEditorPointerOver;
    private bool _isEndpointEditorDirty;
    private EndpointEditorTarget _endpointEditorTarget;
    private Point _endpointEditorAnchor;
    private double _endpointEditorDistanceToPanel = double.PositiveInfinity;
    private Point _previousMousePosition;
    private double _cameraYaw = 0.69;
    private double _cameraPitch = 0.43;
    private double _cameraRadius = 7.2;
    private double _axisLength = 2.25;

    public MainWindow()
    {
        InitializeComponent();

        StrategiesItemsControl.ItemsSource = _strategies;
        _saveTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        _saveTimer.Tick += SaveTimer_Tick;
        _endpointEditorHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(450)
        };
        _endpointEditorHideTimer.Tick += (_, _) =>
        {
            _endpointEditorHideTimer.Stop();
            if (!_isEndpointEditorPointerOver && !_isEndpointEditorDirty)
            {
                HideEndpointEditor();
            }
        };
        InitializeRotationFeature();
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        _config = _configService.Load(out string? warning);
        _cameraYaw = _config.CameraYawRadians;
        _cameraPitch = _config.CameraPitchRadians;
        _direction = new Vector3D(_config.DirectionX, _config.DirectionY, _config.DirectionZ);
        if (_direction.LengthSquared < 1e-20)
        {
            _direction = new Vector3D(1, 0, 0);
        }
        else
        {
            _direction.Normalize();
        }

        foreach (DisplayStrategyConfig strategyConfig in _config.DisplayStrategies)
        {
            AddStrategyViewModel(strategyConfig);
        }

        LoadRotationFeature();

        UpdateStrategyTitles();
        CoordinateSystemComboBox.SelectedIndex = _config.CoordinateSystem == CoordinateSystemNames.LeftHanded ? 1 : 0;
        GlobalVectorLengthTextBox.Text = FormatEditableNumber(_config.VectorLength);
        SaveStatusText.ToolTip = _configService.ConfigPath;
        _isInitialized = true;

        UpdateSceneScale();
        BuildStaticScene();
        RefreshViewportMode();
        UpdateAllValues();
        UpdateCoordinateBadge();
        UpdateEmptyStrategyMessage();

        if (!string.IsNullOrWhiteSpace(warning))
        {
            SetStatus(warning, isError: true);
        }
        else
        {
            SetStatus("配置会自动保存到程序所在目录");
        }

        ScheduleSave();
        Dispatcher.BeginInvoke(UpdateAxisLabels, DispatcherPriority.Loaded);
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_isInitialized)
        {
            return;
        }

        _saveTimer.Stop();
        StoreDirectionInConfig();
        StoreRotationInConfig();
        StoreCameraInConfig();
        if (!_configService.TrySave(_config, out string? error) && !string.IsNullOrWhiteSpace(error))
        {
            MessageBox.Show(
                this,
                error,
                "配置保存失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void CoordinateSystemComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || CoordinateSystemComboBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        _config.CoordinateSystem = item.Tag as string == CoordinateSystemNames.LeftHanded
            ? CoordinateSystemNames.LeftHanded
            : CoordinateSystemNames.RightHanded;

        if (!IsRotationMode)
        {
            BuildStaticScene();
            UpdateVectorModel();
            UpdateCoordinateBadge();
        }
        ScheduleSave();
        Dispatcher.BeginInvoke(UpdateAxisLabels, DispatcherPriority.Render);
    }

    private void VectorComponentTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _isSynchronizingVectorInputs)
        {
            return;
        }

        if (!TryReadVectorComponents(out Vector3D vector))
        {
            SetStatus("X、Y、Z 分量必须是有限数值。", isError: true);
            return;
        }

        if (!TryCalculateVectorLength(vector, out double length))
        {
            SetVectorComponentValidity(XValueTextBox, false);
            SetVectorComponentValidity(YValueTextBox, false);
            SetVectorComponentValidity(ZValueTextBox, false);
            SetStatus("向量分量过大，无法计算有效长度。", isError: true);
            return;
        }

        if (length > 0.0)
        {
            _direction = vector / length;
            _direction.Normalize();
        }

        _config.VectorLength = length;
        StoreDirectionInConfig();

        _isSynchronizingVectorInputs = true;
        try
        {
            GlobalVectorLengthTextBox.Text = FormatEditableNumber(length);
        }
        finally
        {
            _isSynchronizingVectorInputs = false;
        }

        UpdateSceneScale();
        BuildStaticScene();
        UpdateVectorModel();
        RefreshStrategyPreviews();
        ScheduleSave();
        Dispatcher.BeginInvoke(UpdateAxisLabels, DispatcherPriority.Render);
    }

    private void GlobalVectorLengthTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _isSynchronizingVectorInputs)
        {
            return;
        }

        if (!TryParseNonNegativeFinite(GlobalVectorLengthTextBox.Text, out double length))
        {
            GlobalVectorLengthTextBox.BorderBrush = new SolidColorBrush(Color.FromRgb(229, 72, 77));
            SetStatus("向量长度必须是大于或等于 0 的有限数值。", isError: true);
            return;
        }

        GlobalVectorLengthTextBox.ClearValue(Control.BorderBrushProperty);
        _config.VectorLength = length;
        UpdateSceneScale();
        BuildStaticScene();
        UpdateVectorModel();
        UpdateAllValues();
        ScheduleSave();
        Dispatcher.BeginInvoke(UpdateAxisLabels, DispatcherPriority.Render);
    }

    private void AddStrategyButton_Click(object sender, RoutedEventArgs e)
    {
        var strategyConfig = new DisplayStrategyConfig
        {
            VectorLength = _config.VectorLength
        };
        _config.DisplayStrategies.Add(strategyConfig);
        AddStrategyViewModel(strategyConfig);
        UpdateStrategyTitles();
        UpdateEmptyStrategyMessage();
        ScheduleSave();
    }

    private void RemoveStrategyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DisplayStrategyViewModel viewModel })
        {
            return;
        }

        viewModel.StrategyChanged -= StrategyViewModel_StrategyChanged;
        _strategies.Remove(viewModel);
        _config.DisplayStrategies.Remove(viewModel.Model);
        UpdateStrategyTitles();
        UpdateEmptyStrategyMessage();
        ScheduleSave();
    }

    private void CopyComponentButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        string value = (button.Tag as string) switch
        {
            "X" => XValueTextBox.Text,
            "Y" => YValueTextBox.Text,
            "Z" => ZValueTextBox.Text,
            _ => string.Empty
        };

        CopyToClipboard(value);
    }

    private void CopyStrategyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: DisplayStrategyViewModel viewModel })
        {
            CopyToClipboard(viewModel.Preview);
        }
    }

    private void PrecisionTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        e.Handled = e.Text.Any(character => !char.IsDigit(character));
    }

    private void NumericTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not UIElement element)
        {
            return;
        }

        element.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        e.Handled = true;
    }

    private void ViewportHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ViewportHost.Focus();
        _previousMousePosition = e.GetPosition(ViewportHost);

        if (IsRotationMode && _hoveredRotationHandle != RotationHandleKind.None)
        {
            BeginRotationHandleDrag();
        }
        else if (!IsRotationMode && _isVectorHandleHovered)
        {
            HideEndpointEditor();
            _isVectorDragging = true;
            ViewportHost.Cursor = Cursors.Hand;
        }
        else
        {
            HideEndpointEditor();
            _isCameraDragging = true;
            _isVectorHandleHovered = false;
            VectorHandleVisual.Content = null;
            _hoveredRotationHandle = RotationHandleKind.None;
            RotationHandleVisual.Content = null;
            ViewportHost.Cursor = Cursors.SizeAll;
        }

        ViewportHost.CaptureMouse();
        e.Handled = true;
    }

    private void ViewportHost_MouseMove(object sender, MouseEventArgs e)
    {
        Point currentPosition = e.GetPosition(ViewportHost);
        if (_isRotationCreating)
        {
            UpdateRotationCreation(currentPosition);
            _previousMousePosition = currentPosition;
            e.Handled = true;
            return;
        }

        if (!_isCameraDragging && !_isVectorDragging &&
            _draggedRotationHandle == RotationHandleKind.None)
        {
            if (IsRotationMode)
            {
                UpdateRotationHandleHover(currentPosition);
            }
            else
            {
                UpdateVectorHandleHover(currentPosition);
            }
            return;
        }

        if (_isCameraDragging)
        {
            Vector delta = currentPosition - _previousMousePosition;
            _cameraYaw = Math.IEEERemainder(_cameraYaw - delta.X * 0.009, Math.Tau);
            _cameraPitch = Math.Clamp(_cameraPitch + delta.Y * 0.009, -1.45, 1.45);
            UpdateCamera();
            UpdateAxisLabels();
        }
        else if (_isVectorDragging)
        {
            RotateDirectionFromPointer(_previousMousePosition, currentPosition);
        }
        else if (_draggedRotationHandle != RotationHandleKind.None)
        {
            RotateRotationHandleFromPointer(_previousMousePosition, currentPosition);
        }

        _previousMousePosition = currentPosition;
        e.Handled = true;
    }

    private void ViewportHost_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_isRotationCreating)
        {
            return;
        }

        EndViewportDrag();
        e.Handled = true;
    }

    private void ViewportHost_LostMouseCapture(object sender, MouseEventArgs e)
    {
        _isRotationCreating = false;
        EndViewportDrag();
    }

    private void ViewportHost_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_isVectorDragging || _isCameraDragging || IsRotationInteractionActive)
        {
            return;
        }

        _isVectorHandleHovered = false;
        _hoveredRotationHandle = RotationHandleKind.None;
        StartEndpointEditorHideDelay();
        UpdateVectorHandleModel();
        UpdateRotationHandleModel();
        ViewportHost.Cursor = Cursors.Arrow;
    }

    private void ViewportHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_isInitialized)
        {
            UpdateCameraRadiusForContent();
        }

        UpdateAxisLabels();
        UpdateEndpointEditorPosition();
        if (IsRotationMode)
        {
            UpdateRotationHandleModel();
        }
        else
        {
            UpdateVectorHandleModel();
        }
    }

    private void EndViewportDrag()
    {
        bool cameraWasDragging = _isCameraDragging;
        _isCameraDragging = false;
        _isVectorDragging = false;
        _draggedRotationHandle = RotationHandleKind.None;
        if (Mouse.Captured == ViewportHost)
        {
            ViewportHost.ReleaseMouseCapture();
        }

        if (ViewportHost.IsMouseOver)
        {
            if (IsRotationMode)
            {
                UpdateRotationHandleHover(Mouse.GetPosition(ViewportHost));
            }
            else
            {
                UpdateVectorHandleHover(Mouse.GetPosition(ViewportHost));
            }
        }
        else
        {
            _isVectorHandleHovered = false;
            VectorHandleVisual.Content = null;
            _hoveredRotationHandle = RotationHandleKind.None;
            RotationHandleVisual.Content = null;
            ViewportHost.Cursor = Cursors.Arrow;
        }

        if (cameraWasDragging)
        {
            StoreCameraInConfig();
            ScheduleSave();
        }
    }

    private void RotateDirectionFromPointer(Point previousPointer, Point currentPointer)
    {
        Vector3D candidate = RotateLogicalVectorByPointerDelta(
            _direction,
            previousPointer,
            currentPointer);
        if (TryGetOrthogonalViewLockedAxis(out Vector3D lockedAxis))
        {
            candidate = PreserveLockedAxisComponent(candidate, _direction, lockedAxis);
        }

        if (candidate.LengthSquared < 1e-20)
        {
            return;
        }

        candidate.Normalize();
        _direction = candidate;

        StoreDirectionInConfig();
        UpdateVectorModel();
        UpdateAllValues();
        ScheduleSave();
    }

    private Vector3D MapPointerToArcball(Point pointer)
    {
        double viewportWidth = Math.Max(1.0, ViewportHost.ActualWidth);
        double viewportHeight = Math.Max(1.0, ViewportHost.ActualHeight);
        double arcballRadius = Math.Max(1.0, Math.Min(viewportWidth, viewportHeight) * 0.38);
        double horizontal = (pointer.X - viewportWidth * 0.5) / arcballRadius;
        double vertical = (viewportHeight * 0.5 - pointer.Y) / arcballRadius;
        double squaredDistance = horizontal * horizontal + vertical * vertical;
        double depth;

        if (squaredDistance > 1.0)
        {
            double inverseLength = 1.0 / Math.Sqrt(squaredDistance);
            horizontal *= inverseLength;
            vertical *= inverseLength;
            depth = 0.0;
        }
        else
        {
            depth = Math.Sqrt(1.0 - squaredDistance);
        }

        GetCameraBasis(out Vector3D forward, out Vector3D right, out Vector3D up);
        Vector3D mapped = right * horizontal + up * vertical - forward * depth;
        mapped.Normalize();
        return mapped;
    }

    private void UpdateSceneScale()
    {
        double safeLength = IsRotationMode ? 1.0 : Math.Min(_config.VectorLength, 1e100);
        _axisLength = Math.Max(2.25, safeLength * 1.18);
        UpdateCameraRadiusForContent();
    }

    private void UpdateCameraRadiusForContent()
    {
        double width = ViewportHost.ActualWidth;
        double height = ViewportHost.ActualHeight;
        double aspectRatio = width > 1.0 && height > 1.0
            ? width / height
            : 16.0 / 10.0;

        double horizontalHalfFieldOfView = SceneCamera.FieldOfView * Math.PI / 360.0;
        double verticalHalfFieldOfView = Math.Atan(
            Math.Tan(horizontalHalfFieldOfView) / aspectRatio);
        double limitingHalfFieldOfView = Math.Min(
            verticalHalfFieldOfView,
            horizontalHalfFieldOfView);

        double safeLength = IsRotationMode ? _axisLength : Math.Min(_config.VectorLength, 1e100);
        double contentRadius = Math.Max(
            _axisLength * 1.12,
            safeLength * 1.12);
        double fitDistance = contentRadius / Math.Max(0.05, Math.Sin(limitingHalfFieldOfView));

        _cameraRadius = fitDistance * 1.08;
        SceneCamera.FarPlaneDistance = Math.Max(1000.0, _cameraRadius * 10.0);
        UpdateCamera();
    }

    private void UpdateCamera()
    {
        double horizontalRadius = _cameraRadius * Math.Cos(_cameraPitch);
        var position = new Point3D(
            horizontalRadius * Math.Sin(_cameraYaw),
            _cameraRadius * Math.Sin(_cameraPitch),
            horizontalRadius * Math.Cos(_cameraYaw));

        SceneCamera.Position = position;
        SceneCamera.LookDirection = new Point3D(0, 0, 0) - position;
        SceneCamera.UpDirection = new Vector3D(0, 1, 0);
        UpdateOrientationGizmo();
    }

    private void OrientationGizmoButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string direction })
        {
            return;
        }

        ResetViewportInteractions();
        if (direction == "Default")
        {
            _cameraYaw = 0.69;
            _cameraPitch = 0.43;
            UpdateCamera();
            UpdateAxisLabels();
            StoreCameraInConfig();
            ScheduleSave();
            e.Handled = true;
            return;
        }

        Vector3D logicalViewDirection = direction switch
        {
            "PositiveX" => new Vector3D(1, 0, 0),
            "NegativeX" => new Vector3D(-1, 0, 0),
            "PositiveY" => new Vector3D(0, 1, 0),
            "NegativeY" => new Vector3D(0, -1, 0),
            "PositiveZ" => new Vector3D(0, 0, 1),
            "NegativeZ" => new Vector3D(0, 0, -1),
            _ => new Vector3D(0, 0, 0)
        };

        if (logicalViewDirection.LengthSquared < 0.5)
        {
            return;
        }

        Vector3D worldViewDirection = LogicalToWorld(logicalViewDirection);
        worldViewDirection.Normalize();
        _cameraYaw = Math.Atan2(worldViewDirection.X, worldViewDirection.Z);
        _cameraPitch = Math.Clamp(Math.Asin(worldViewDirection.Y), -1.45, 1.45);

        UpdateCamera();
        UpdateAxisLabels();
        StoreCameraInConfig();
        ScheduleSave();
        e.Handled = true;
    }

    private void UpdateOrientationGizmo()
    {
        if (OrientationGizmoCanvas is null)
        {
            return;
        }

        GetCameraBasis(out Vector3D forward, out Vector3D right, out Vector3D up);
        PositionOrientationGizmoAxis(
            LogicalToWorld(new Vector3D(1, 0, 0)),
            forward,
            right,
            up,
            GizmoXAxisLine,
            GizmoPositiveXButton,
            GizmoNegativeXButton);
        PositionOrientationGizmoAxis(
            LogicalToWorld(new Vector3D(0, 1, 0)),
            forward,
            right,
            up,
            GizmoYAxisLine,
            GizmoPositiveYButton,
            GizmoNegativeYButton);
        PositionOrientationGizmoAxis(
            LogicalToWorld(new Vector3D(0, 0, 1)),
            forward,
            right,
            up,
            GizmoZAxisLine,
            GizmoPositiveZButton,
            GizmoNegativeZButton);
    }

    private static void PositionOrientationGizmoAxis(
        Vector3D worldAxis,
        Vector3D cameraForward,
        Vector3D cameraRight,
        Vector3D cameraUp,
        Line line,
        FrameworkElement positiveButton,
        FrameworkElement negativeButton)
    {
        const double center = 54.0;
        const double radius = 31.0;

        worldAxis.Normalize();
        double deltaX = Vector3D.DotProduct(worldAxis, cameraRight) * radius;
        double deltaY = -Vector3D.DotProduct(worldAxis, cameraUp) * radius;
        double positiveX = center + deltaX;
        double positiveY = center + deltaY;
        double negativeX = center - deltaX;
        double negativeY = center - deltaY;

        line.X1 = negativeX;
        line.Y1 = negativeY;
        line.X2 = positiveX;
        line.Y2 = positiveY;

        PositionGizmoButton(positiveButton, positiveX, positiveY);
        PositionGizmoButton(negativeButton, negativeX, negativeY);

        double positiveDepth = Vector3D.DotProduct(worldAxis, cameraForward);
        positiveButton.Opacity = positiveDepth < 0.0 ? 1.0 : 0.72;
        negativeButton.Opacity = positiveDepth > 0.0 ? 1.0 : 0.72;
        Panel.SetZIndex(positiveButton, positiveDepth < 0.0 ? 3 : 1);
        Panel.SetZIndex(negativeButton, positiveDepth > 0.0 ? 3 : 1);
    }

    private static void PositionGizmoButton(FrameworkElement button, double centerX, double centerY)
    {
        Canvas.SetLeft(button, centerX - button.Width * 0.5);
        Canvas.SetTop(button, centerY - button.Height * 0.5);
    }

    private void BuildStaticScene()
    {
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(106, 117, 140)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(238, 242, 255), new Vector3D(-1, -1.4, -1)));
        scene.Children.Add(new DirectionalLight(Color.FromRgb(99, 112, 145), new Vector3D(1, 0.25, 0.8)));

        AddGrid(scene);

        double axisRadius = _axisLength * 0.008;
        Point3D origin = new(0, 0, 0);
        AddAxis(scene, origin, new Vector3D(1, 0, 0), XAxisColor, axisRadius);
        AddAxis(scene, origin, new Vector3D(0, 1, 0), YAxisColor, axisRadius);
        AddAxis(scene, origin, new Vector3D(0, 0, 1), ZAxisColor, axisRadius);

        scene.Children.Add(MeshFactory.CreateSphere(
            origin,
            _axisLength * 0.035,
            OriginMarkerColor,
            18,
            10));

        SceneVisual.Content = scene;
        UpdateOrientationGizmo();
    }

    private void AddGrid(Model3DGroup scene)
    {
        const int divisions = 10;
        double halfExtent = _axisLength;
        double spacing = halfExtent * 2.0 / divisions;
        double lineRadius = _axisLength * 0.00125;

        for (int index = 0; index <= divisions; index++)
        {
            double offset = -halfExtent + index * spacing;
            byte alpha = index == divisions / 2 ? (byte)70 : (byte)35;
            Color gridColor = Color.FromArgb(alpha, 126, 144, 177);

            scene.Children.Add(MeshFactory.CreateCylinder(
                new Point3D(-halfExtent, 0, offset),
                new Point3D(halfExtent, 0, offset),
                lineRadius,
                gridColor,
                8));
            scene.Children.Add(MeshFactory.CreateCylinder(
                new Point3D(offset, 0, -halfExtent),
                new Point3D(offset, 0, halfExtent),
                lineRadius,
                gridColor,
                8));
        }
    }

    private void AddAxis(
        Model3DGroup scene,
        Point3D origin,
        Vector3D logicalAxis,
        Color color,
        double radius)
    {
        Vector3D worldAxis = LogicalToWorld(logicalAxis);
        Point3D positiveEnd = origin + worldAxis * _axisLength;
        Point3D negativeEnd = origin - worldAxis * (_axisLength * 0.78);
        Color negativeColor = Color.FromArgb(88, color.R, color.G, color.B);

        scene.Children.Add(MeshFactory.CreateCylinder(origin, negativeEnd, radius * 0.58, negativeColor, 12));
        scene.Children.Add(MeshFactory.CreateArrow(origin, positiveEnd, radius, color, 0.12));
    }

    private void UpdateVectorModel()
    {
        if (IsRotationMode)
        {
            VectorVisual.Content = null;
            VectorHandleVisual.Content = null;
            return;
        }

        Vector3D vector = _direction * _config.VectorLength;
        Vector3D worldVector = LogicalToWorld(vector);
        if (worldVector.LengthSquared < 1e-20)
        {
            VectorVisual.Content = null;
            UpdateVectorHandleModel();
            return;
        }

        double shaftRadius = _axisLength * 0.017;
        VectorVisual.Content = MeshFactory.CreateCylinder(
            new Point3D(0, 0, 0),
            new Point3D(worldVector.X, worldVector.Y, worldVector.Z),
            shaftRadius,
            VectorColor,
            20);
        UpdateVectorHandleModel();
    }

    private void UpdateAllValues()
    {
        Vector3D scaled = _direction * _config.VectorLength;
        _isSynchronizingVectorInputs = true;
        try
        {
            XValueTextBox.Text = FormatInspectorComponent(scaled.X);
            YValueTextBox.Text = FormatInspectorComponent(scaled.Y);
            ZValueTextBox.Text = FormatInspectorComponent(scaled.Z);
            SetVectorComponentValidity(XValueTextBox, true);
            SetVectorComponentValidity(YValueTextBox, true);
            SetVectorComponentValidity(ZValueTextBox, true);
        }
        finally
        {
            _isSynchronizingVectorInputs = false;
        }

        RefreshStrategyPreviews();
    }

    private void RefreshStrategyPreviews()
    {
        foreach (DisplayStrategyViewModel strategy in _strategies)
        {
            strategy.SetDirection(_direction);
        }
    }

    private void UpdateAxisLabels()
    {
        if (!_isInitialized || ViewportHost.ActualWidth <= 0 || ViewportHost.ActualHeight <= 0)
        {
            return;
        }

        PositionAxisLabel(XAxisLabel, LogicalToWorld(new Vector3D(_axisLength * 1.08, 0, 0)));
        PositionAxisLabel(YAxisLabel, LogicalToWorld(new Vector3D(0, _axisLength * 1.08, 0)));
        PositionAxisLabel(ZAxisLabel, LogicalToWorld(new Vector3D(0, 0, _axisLength * 1.08)));
    }

    private void ShowEndpointEditor(EndpointEditorTarget target, Point endpoint)
    {
        if (target == EndpointEditorTarget.None)
        {
            return;
        }

        _endpointEditorHideTimer.Stop();
        _endpointEditorAnchor = endpoint;
        _endpointEditorDistanceToPanel = double.PositiveInfinity;
        bool shouldPopulate =
            _endpointEditorTarget != target ||
            EndpointEditorPanel.Visibility != Visibility.Visible;
        _endpointEditorTarget = target;
        if (shouldPopulate)
        {
            PopulateEndpointEditor(GetEndpointEditorVector(target));
            EndpointEditorPanel.ToolTip = target switch
            {
                EndpointEditorTarget.Vector => "编辑向量方向，确认时自动归一化",
                EndpointEditorTarget.RotationStartEdge => "编辑扇形起始边方向，确认时自动归一化",
                EndpointEditorTarget.RotationEndEdge => "编辑扇形结束边方向，确认时自动归一化",
                EndpointEditorTarget.RotationAxis => "编辑旋转轴，确认时自动归一化",
                _ => null
            };
        }

        EndpointEditorPanel.Visibility = Visibility.Visible;
        PositionEndpointEditor(endpoint);
    }

    private void PopulateEndpointEditor(Vector3D value)
    {
        _isSynchronizingEndpointEditor = true;
        try
        {
            EndpointEditorXTextBox.Text = FormatInspectorComponent(value.X);
            EndpointEditorYTextBox.Text = FormatInspectorComponent(value.Y);
            EndpointEditorZTextBox.Text = FormatInspectorComponent(value.Z);
            SetEndpointEditorInputValidity(EndpointEditorXTextBox, true);
            SetEndpointEditorInputValidity(EndpointEditorYTextBox, true);
            SetEndpointEditorInputValidity(EndpointEditorZTextBox, true);
            _isEndpointEditorDirty = false;
        }
        finally
        {
            _isSynchronizingEndpointEditor = false;
        }
    }

    private Vector3D GetEndpointEditorVector(EndpointEditorTarget target) => target switch
    {
        EndpointEditorTarget.Vector => _direction,
        EndpointEditorTarget.RotationStartEdge => _rotationStartDirection,
        EndpointEditorTarget.RotationEndEdge => _rotationEndDirection,
        EndpointEditorTarget.RotationAxis => _rotationAxis,
        _ => new Vector3D()
    };

    private void HandleEndpointEditorPointerDeparture(Point pointer)
    {
        if (_endpointEditorTarget == EndpointEditorTarget.None || _isEndpointEditorPointerOver)
        {
            return;
        }

        if (_isEndpointEditorDirty)
        {
            _endpointEditorHideTimer.Stop();
            return;
        }

        if (!IsPointerInsideEndpointEditorBridge(pointer))
        {
            StartEndpointEditorHideDelay();
            return;
        }

        double distanceToPanel = GetDistanceToEndpointEditor(pointer);
        if (distanceToPanel > _endpointEditorDistanceToPanel + 0.75)
        {
            StartEndpointEditorHideDelay();
            return;
        }

        StartEndpointEditorHideDelay(
            restart: distanceToPanel < _endpointEditorDistanceToPanel - 0.1);
        _endpointEditorDistanceToPanel = distanceToPanel;
    }

    private void StartEndpointEditorHideDelay(bool restart = false)
    {
        if (_endpointEditorTarget == EndpointEditorTarget.None || _isEndpointEditorDirty)
        {
            return;
        }

        if (restart)
        {
            _endpointEditorHideTimer.Stop();
        }

        if (!_endpointEditorHideTimer.IsEnabled)
        {
            _endpointEditorHideTimer.Start();
        }
    }

    private bool IsPointerInsideEndpointEditorBridge(Point pointer)
    {
        if (EndpointEditorPanel.Visibility != Visibility.Visible)
        {
            return false;
        }

        double left = Canvas.GetLeft(EndpointEditorPanel);
        double top = Canvas.GetTop(EndpointEditorPanel);
        double width = Math.Max(EndpointEditorPanel.ActualWidth, EndpointEditorPanel.DesiredSize.Width);
        double height = Math.Max(EndpointEditorPanel.ActualHeight, EndpointEditorPanel.DesiredSize.Height);
        if (!double.IsFinite(left) || !double.IsFinite(top) || width <= 0.0 || height <= 0.0)
        {
            return false;
        }

        var panelBounds = new Rect(left, top, width, height);
        if (panelBounds.Contains(pointer))
        {
            return true;
        }

        Point topLeft = panelBounds.TopLeft;
        Point topRight = panelBounds.TopRight;
        Point bottomLeft = panelBounds.BottomLeft;
        Point bottomRight = panelBounds.BottomRight;
        (Point Start, Point End)[] edges =
        [
            (topLeft, bottomLeft),
            (topRight, bottomRight),
            (topLeft, topRight),
            (bottomLeft, bottomRight)
        ];

        (Point Start, Point End) nearestEdge = edges[0];
        double nearestDistance = double.PositiveInfinity;
        foreach ((Point start, Point end) in edges)
        {
            double distance = DistanceToLineSegment(_endpointEditorAnchor, start, end);
            if (distance < nearestDistance)
            {
                nearestDistance = distance;
                nearestEdge = (start, end);
            }
        }

        Vector edgeDirection = nearestEdge.End - nearestEdge.Start;
        if (edgeDirection.LengthSquared > 1e-12)
        {
            edgeDirection.Normalize();
            nearestEdge.Start -= edgeDirection * 6.0;
            nearestEdge.End += edgeDirection * 6.0;
        }

        return IsPointInsideTriangle(
            pointer,
            _endpointEditorAnchor,
            nearestEdge.Start,
            nearestEdge.End);
    }

    private static double DistanceToLineSegment(Point point, Point start, Point end)
    {
        Vector segment = end - start;
        if (segment.LengthSquared < 1e-12)
        {
            return (point - start).Length;
        }

        double position = Math.Clamp(
            Vector.Multiply(point - start, segment) / segment.LengthSquared,
            0.0,
            1.0);
        Point closest = start + segment * position;
        return (point - closest).Length;
    }

    private double GetDistanceToEndpointEditor(Point pointer)
    {
        double left = Canvas.GetLeft(EndpointEditorPanel);
        double top = Canvas.GetTop(EndpointEditorPanel);
        double width = Math.Max(EndpointEditorPanel.ActualWidth, EndpointEditorPanel.DesiredSize.Width);
        double height = Math.Max(EndpointEditorPanel.ActualHeight, EndpointEditorPanel.DesiredSize.Height);
        if (!double.IsFinite(left) || !double.IsFinite(top) || width <= 0.0 || height <= 0.0)
        {
            return double.PositiveInfinity;
        }

        var bounds = new Rect(left, top, width, height);
        double horizontalDistance = pointer.X < bounds.Left
            ? bounds.Left - pointer.X
            : pointer.X > bounds.Right
                ? pointer.X - bounds.Right
                : 0.0;
        double verticalDistance = pointer.Y < bounds.Top
            ? bounds.Top - pointer.Y
            : pointer.Y > bounds.Bottom
                ? pointer.Y - bounds.Bottom
                : 0.0;
        return Math.Sqrt(
            horizontalDistance * horizontalDistance +
            verticalDistance * verticalDistance);
    }

    private static bool IsPointInsideTriangle(Point point, Point first, Point second, Point third)
    {
        static double Cross(Point pointToTest, Point edgeStart, Point edgeEnd) =>
            (pointToTest.X - edgeEnd.X) * (edgeStart.Y - edgeEnd.Y) -
            (edgeStart.X - edgeEnd.X) * (pointToTest.Y - edgeEnd.Y);

        double firstSign = Cross(point, first, second);
        double secondSign = Cross(point, second, third);
        double thirdSign = Cross(point, third, first);
        bool hasNegative = firstSign < -1.0 || secondSign < -1.0 || thirdSign < -1.0;
        bool hasPositive = firstSign > 1.0 || secondSign > 1.0 || thirdSign > 1.0;
        return !(hasNegative && hasPositive);
    }

    private void HideEndpointEditor()
    {
        _endpointEditorHideTimer.Stop();
        EndpointEditorPanel.Visibility = Visibility.Collapsed;
        _endpointEditorTarget = EndpointEditorTarget.None;
        _isEndpointEditorPointerOver = false;
        _isEndpointEditorDirty = false;
        _endpointEditorDistanceToPanel = double.PositiveInfinity;
        SetEndpointEditorInputValidity(EndpointEditorXTextBox, true);
        SetEndpointEditorInputValidity(EndpointEditorYTextBox, true);
        SetEndpointEditorInputValidity(EndpointEditorZTextBox, true);
        UpdateVectorHandleModel();
        UpdateRotationHandleModel();
    }

    private void PositionEndpointEditor(Point endpoint)
    {
        const double viewportPadding = 16.0;
        const double endpointGap = EndpointHitRadius + 12.0;

        EndpointEditorPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double editorWidth = Math.Max(EndpointEditorPanel.ActualWidth, EndpointEditorPanel.DesiredSize.Width);
        double editorHeight = Math.Max(EndpointEditorPanel.ActualHeight, EndpointEditorPanel.DesiredSize.Height);
        double viewportWidth = ViewportHost.ActualWidth;
        double viewportHeight = ViewportHost.ActualHeight;
        if (editorWidth <= 0.0 || editorHeight <= 0.0 ||
            viewportWidth <= 0.0 || viewportHeight <= 0.0)
        {
            return;
        }

        Point[] candidates =
        [
            new Point(endpoint.X + endpointGap, endpoint.Y - editorHeight * 0.5),
            new Point(endpoint.X - endpointGap - editorWidth, endpoint.Y - editorHeight * 0.5),
            new Point(endpoint.X - editorWidth * 0.5, endpoint.Y + endpointGap),
            new Point(endpoint.X - editorWidth * 0.5, endpoint.Y - endpointGap - editorHeight)
        ];

        Point selected = candidates[0];
        bool found = false;
        foreach (Point candidate in candidates)
        {
            if (candidate.X >= viewportPadding &&
                candidate.Y >= viewportPadding &&
                candidate.X + editorWidth <= viewportWidth - viewportPadding &&
                candidate.Y + editorHeight <= viewportHeight - viewportPadding)
            {
                selected = candidate;
                found = true;
                break;
            }
        }

        if (!found)
        {
            bool placeBelow = endpoint.Y <= viewportHeight * 0.5;
            selected = placeBelow ? candidates[2] : candidates[3];
            selected.X = Math.Clamp(
                selected.X,
                viewportPadding,
                Math.Max(viewportPadding, viewportWidth - viewportPadding - editorWidth));
            selected.Y = Math.Clamp(
                selected.Y,
                viewportPadding,
                Math.Max(viewportPadding, viewportHeight - viewportPadding - editorHeight));
        }

        Canvas.SetLeft(EndpointEditorPanel, selected.X);
        Canvas.SetTop(EndpointEditorPanel, selected.Y);
    }

    private void UpdateEndpointEditorPosition()
    {
        if (_endpointEditorTarget == EndpointEditorTarget.None ||
            EndpointEditorPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        if (TryGetEndpointEditorScreenPoint(_endpointEditorTarget, out Point endpoint))
        {
            PositionEndpointEditor(endpoint);
        }
        else
        {
            HideEndpointEditor();
        }
    }

    private bool TryGetEndpointEditorScreenPoint(EndpointEditorTarget target, out Point endpoint)
    {
        if (target == EndpointEditorTarget.Vector)
        {
            return TryGetVectorEndpointScreen(out endpoint);
        }

        RotationHandleKind handle = target switch
        {
            EndpointEditorTarget.RotationStartEdge => RotationHandleKind.StartEdge,
            EndpointEditorTarget.RotationEndEdge => RotationHandleKind.EndEdge,
            EndpointEditorTarget.RotationAxis => RotationHandleKind.Axis,
            _ => RotationHandleKind.None
        };
        if (handle == RotationHandleKind.None)
        {
            endpoint = default;
            return false;
        }

        Vector3D logicalPoint = GetRotationHandleLogicalPoint(handle);
        Vector3D worldPoint = LogicalToWorld(logicalPoint);
        return TryProject(new Point3D(worldPoint.X, worldPoint.Y, worldPoint.Z), out endpoint);
    }

    private void EndpointEditorPanel_MouseEnter(object sender, MouseEventArgs e)
    {
        _isEndpointEditorPointerOver = true;
        _endpointEditorHideTimer.Stop();
        UpdateVectorHandleModel();
        UpdateRotationHandleModel();
    }

    private void EndpointEditorPanel_MouseLeave(object sender, MouseEventArgs e)
    {
        _isEndpointEditorPointerOver = false;
        StartEndpointEditorHideDelay();
    }

    private void EndpointEditorPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        e.Handled = true;

    private void EndpointEditorTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isSynchronizingEndpointEditor ||
            _endpointEditorTarget == EndpointEditorTarget.None ||
            EndpointEditorPanel.Visibility != Visibility.Visible)
        {
            return;
        }

        _isEndpointEditorDirty = true;
        _endpointEditorHideTimer.Stop();
    }

    private void InspectorPanel_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (_endpointEditorTarget != EndpointEditorTarget.None)
        {
            HideEndpointEditor();
        }
    }

    private void InspectorPanel_PreviewGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_endpointEditorTarget != EndpointEditorTarget.None)
        {
            HideEndpointEditor();
        }
    }

    private void InspectorPanel_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_endpointEditorTarget != EndpointEditorTarget.None)
        {
            HideEndpointEditor();
        }
    }

    private void InspectorPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_endpointEditorTarget != EndpointEditorTarget.None)
        {
            HideEndpointEditor();
        }
    }

    private void EndpointEditorTextBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        ApplyEndpointEditor();
        e.Handled = true;
    }

    private void ApplyEndpointEditorButton_Click(object sender, RoutedEventArgs e) =>
        ApplyEndpointEditor();

    private void ApplyEndpointEditor()
    {
        bool xIsValid = TryParseFinite(EndpointEditorXTextBox.Text, out double x);
        bool yIsValid = TryParseFinite(EndpointEditorYTextBox.Text, out double y);
        bool zIsValid = TryParseFinite(EndpointEditorZTextBox.Text, out double z);
        SetEndpointEditorInputValidity(EndpointEditorXTextBox, xIsValid);
        SetEndpointEditorInputValidity(EndpointEditorYTextBox, yIsValid);
        SetEndpointEditorInputValidity(EndpointEditorZTextBox, zIsValid);
        if (!xIsValid || !yIsValid || !zIsValid)
        {
            SetStatus("端点方向的 X、Y、Z 必须是有限数值。", isError: true);
            return;
        }

        var normalized = new Vector3D(x, y, z);
        if (normalized.LengthSquared < 1e-20 || !double.IsFinite(normalized.LengthSquared))
        {
            SetEndpointEditorInputValidity(EndpointEditorXTextBox, false);
            SetEndpointEditorInputValidity(EndpointEditorYTextBox, false);
            SetEndpointEditorInputValidity(EndpointEditorZTextBox, false);
            SetStatus("端点方向不能是零向量。", isError: true);
            return;
        }
        normalized.Normalize();

        EndpointEditorTarget target = _endpointEditorTarget;
        switch (target)
        {
            case EndpointEditorTarget.Vector:
                _direction = normalized;
                StoreDirectionInConfig();
                UpdateVectorModel();
                UpdateAllValues();
                ScheduleSave();
                break;

            case EndpointEditorTarget.RotationStartEdge:
            case EndpointEditorTarget.RotationEndEdge:
            {
                Vector3D projected = RotationMath.ProjectOntoPlane(normalized, _rotationAxis);
                if (projected.LengthSquared < 1e-12)
                {
                    SetStatus("该方向与旋转轴平行，不能作为扇形边。", isError: true);
                    return;
                }
                projected.Normalize();
                if (target == EndpointEditorTarget.RotationStartEdge)
                {
                    _rotationStartDirection = projected;
                }
                else
                {
                    _rotationEndDirection = projected;
                }
                _rotationAngleDegrees = RotationMath.SignedAngleDegrees(
                    _rotationStartDirection,
                    _rotationEndDirection,
                    _rotationAxis);
                FinalizeRotationState(RotationInputSource.None);
                break;
            }

            case EndpointEditorTarget.RotationAxis:
            {
                Vector3D projectedStart = RotationMath.ProjectOntoPlane(
                    _rotationStartDirection,
                    normalized);
                Vector3D projectedEnd = RotationMath.ProjectOntoPlane(
                    _rotationEndDirection,
                    normalized);
                if (projectedStart.LengthSquared < 1e-12 || projectedEnd.LengthSquared < 1e-12)
                {
                    projectedStart = RotationMath.FindPerpendicular(normalized);
                    projectedEnd = RotationMath.Rotate(
                        projectedStart,
                        normalized,
                        _rotationAngleDegrees);
                }
                projectedStart.Normalize();
                projectedEnd.Normalize();
                _rotationAxis = normalized;
                _rotationAxisRaw = normalized;
                _rotationAxisEditedSinceNormalization = false;
                _rotationStartDirection = projectedStart;
                _rotationEndDirection = projectedEnd;
                _rotationAngleDegrees = RotationMath.SignedAngleDegrees(
                    projectedStart,
                    projectedEnd,
                    normalized);
                FinalizeRotationState(RotationInputSource.None);
                break;
            }

            default:
                return;
        }

        SetStatus("已归一化并更新端点方向");
        HideEndpointEditor();
    }

    private static void SetEndpointEditorInputValidity(TextBox textBox, bool isValid)
    {
        if (isValid)
        {
            textBox.ClearValue(Control.BorderBrushProperty);
        }
        else
        {
            textBox.BorderBrush = new SolidColorBrush(Color.FromRgb(229, 72, 77));
        }
    }

    private void UpdateVectorHandleHover(Point pointer)
    {
        if (!TryGetVectorEndpointScreen(out Point endpoint))
        {
            _isVectorHandleHovered = false;
            HideEndpointEditor();
            VectorHandleVisual.Content = null;
            ViewportHost.Cursor = Cursors.SizeAll;
            return;
        }

        Vector offset = pointer - endpoint;
        _isVectorHandleHovered = offset.Length <= EndpointHitRadius;
        if (_isVectorHandleHovered)
        {
            ShowEndpointEditor(EndpointEditorTarget.Vector, endpoint);
        }
        else
        {
            HandleEndpointEditorPointerDeparture(pointer);
        }
        ViewportHost.Cursor = _isVectorHandleHovered ? Cursors.Hand : Cursors.SizeAll;
        UpdateVectorHandleModel();
    }

    private void UpdateVectorHandleModel()
    {
        bool editorKeepsHandleVisible =
            _endpointEditorTarget == EndpointEditorTarget.Vector &&
            EndpointEditorPanel.Visibility == Visibility.Visible;
        if (!_isVectorHandleHovered && !_isVectorDragging && !editorKeepsHandleVisible)
        {
            VectorHandleVisual.Content = null;
            return;
        }

        Vector3D logicalEndpoint = _direction * _config.VectorLength;
        Vector3D worldEndpoint = LogicalToWorld(logicalEndpoint);
        VectorHandleVisual.Content = MeshFactory.CreateSphere(
            new Point3D(worldEndpoint.X, worldEndpoint.Y, worldEndpoint.Z),
            _axisLength * 0.035,
            OriginMarkerColor,
            18,
            10);
    }

    private bool TryGetVectorEndpointScreen(out Point endpoint)
    {
        Vector3D logicalEndpoint = _direction * _config.VectorLength;
        Vector3D worldEndpoint = LogicalToWorld(logicalEndpoint);
        return TryProject(
            new Point3D(worldEndpoint.X, worldEndpoint.Y, worldEndpoint.Z),
            out endpoint);
    }

    private void PositionAxisLabel(FrameworkElement label, Vector3D worldPosition)
    {
        if (!TryProject(new Point3D(worldPosition.X, worldPosition.Y, worldPosition.Z), out Point projected))
        {
            label.Visibility = Visibility.Collapsed;
            return;
        }

        label.Visibility = Visibility.Visible;
        double labelWidth = label.ActualWidth > 0 ? label.ActualWidth : 24;
        double labelHeight = label.ActualHeight > 0 ? label.ActualHeight : 24;
        Canvas.SetLeft(label, projected.X - labelWidth * 0.5);
        Canvas.SetTop(label, projected.Y - labelHeight * 0.5);
    }

    private bool TryProject(Point3D point, out Point projected)
    {
        projected = default;
        double width = ViewportHost.ActualWidth;
        double height = ViewportHost.ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return false;
        }

        GetCameraBasis(out Vector3D forward, out Vector3D right, out Vector3D up);
        Vector3D relative = point - SceneCamera.Position;
        double depth = Vector3D.DotProduct(relative, forward);
        if (depth <= SceneCamera.NearPlaneDistance)
        {
            return false;
        }

        // WPF defines PerspectiveCamera.FieldOfView as the horizontal field of view.
        double halfHorizontalField = Math.Tan(SceneCamera.FieldOfView * Math.PI / 360.0);
        double halfVerticalField = halfHorizontalField * height / width;
        double normalizedX = Vector3D.DotProduct(relative, right) / (depth * halfHorizontalField);
        double normalizedY = Vector3D.DotProduct(relative, up) / (depth * halfVerticalField);

        projected = new Point(
            (normalizedX + 1.0) * width * 0.5,
            (1.0 - normalizedY) * height * 0.5);
        return double.IsFinite(projected.X) && double.IsFinite(projected.Y);
    }

    private void GetCameraBasis(out Vector3D forward, out Vector3D right, out Vector3D up)
    {
        forward = SceneCamera.LookDirection;
        forward.Normalize();
        right = Vector3D.CrossProduct(forward, SceneCamera.UpDirection);
        right.Normalize();
        up = Vector3D.CrossProduct(right, forward);
        up.Normalize();
    }

    private Vector3D LogicalToWorld(Vector3D logical) =>
        ActiveCoordinateSystem == CoordinateSystemNames.LeftHanded
            ? new Vector3D(logical.X, logical.Y, -logical.Z)
            : logical;

    private Vector3D WorldToLogical(Vector3D world) =>
        ActiveCoordinateSystem == CoordinateSystemNames.LeftHanded
            ? new Vector3D(world.X, world.Y, -world.Z)
            : world;

    private bool TryGetOrthogonalViewLockedAxis(out Vector3D lockedAxis)
    {
        Vector3D worldForward = SceneCamera.LookDirection;
        if (worldForward.LengthSquared < 1e-20)
        {
            lockedAxis = default;
            return false;
        }

        worldForward.Normalize();
        Vector3D logicalForward = WorldToLogical(worldForward);
        logicalForward.Normalize();

        double absoluteX = Math.Abs(logicalForward.X);
        double absoluteY = Math.Abs(logicalForward.Y);
        double absoluteZ = Math.Abs(logicalForward.Z);
        double dominantComponent = Math.Max(absoluteX, Math.Max(absoluteY, absoluteZ));
        if (dominantComponent < 0.98)
        {
            lockedAxis = default;
            return false;
        }

        lockedAxis = dominantComponent == absoluteX
            ? new Vector3D(1, 0, 0)
            : dominantComponent == absoluteY
                ? new Vector3D(0, 1, 0)
                : new Vector3D(0, 0, 1);
        return true;
    }

    private static Vector3D PreserveLockedAxisComponent(
        Vector3D candidate,
        Vector3D original,
        Vector3D lockedAxis)
    {
        double originalLengthSquared = original.LengthSquared;
        double lockedComponent = Vector3D.DotProduct(original, lockedAxis);
        double planarLengthSquared = Math.Max(
            0.0,
            originalLengthSquared - lockedComponent * lockedComponent);
        if (planarLengthSquared < 1e-20)
        {
            return original;
        }

        Vector3D candidateInViewPlane =
            candidate - lockedAxis * Vector3D.DotProduct(candidate, lockedAxis);
        if (candidateInViewPlane.LengthSquared < 1e-20)
        {
            candidateInViewPlane = original - lockedAxis * lockedComponent;
        }

        candidateInViewPlane.Normalize();
        return lockedAxis * lockedComponent +
               candidateInViewPlane * Math.Sqrt(planarLengthSquared);
    }

    private void AddStrategyViewModel(DisplayStrategyConfig strategyConfig)
    {
        var viewModel = new DisplayStrategyViewModel(strategyConfig);
        viewModel.SetDirection(_direction);
        viewModel.StrategyChanged += StrategyViewModel_StrategyChanged;
        _strategies.Add(viewModel);
    }

    private void StrategyViewModel_StrategyChanged(object? sender, EventArgs e) => ScheduleSave();

    private void UpdateStrategyTitles()
    {
        for (int index = 0; index < _strategies.Count; index++)
        {
            _strategies[index].Title = $"文本 {index + 1}";
        }
    }

    private void UpdateEmptyStrategyMessage() =>
        EmptyStrategiesText.Visibility = _strategies.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void UpdateCoordinateBadge() =>
        CoordinateBadge.Text = ActiveCoordinateSystem == CoordinateSystemNames.LeftHanded
            ? "左手坐标系"
            : "右手坐标系";

    private void StoreDirectionInConfig()
    {
        _config.DirectionX = _direction.X;
        _config.DirectionY = _direction.Y;
        _config.DirectionZ = _direction.Z;
    }

    private void StoreCameraInConfig()
    {
        _config.CameraYawRadians = _cameraYaw;
        _config.CameraPitchRadians = _cameraPitch;
    }

    private void ScheduleSave()
    {
        if (!_isInitialized)
        {
            return;
        }

        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveTimer_Tick(object? sender, EventArgs e)
    {
        _saveTimer.Stop();
        StoreDirectionInConfig();
        StoreRotationInConfig();
        StoreCameraInConfig();

        if (_configService.TrySave(_config, out string? error))
        {
            SetStatus($"已自动保存  {DateTime.Now:HH:mm:ss}");
        }
        else
        {
            SetStatus(error ?? "配置保存失败。", isError: true);
        }
    }

    private void CopyToClipboard(string value)
    {
        try
        {
            Clipboard.SetText(value ?? string.Empty);
            SetStatus("已复制到剪贴板");
        }
        catch (Exception exception)
        {
            SetStatus($"复制失败：{exception.Message}", isError: true);
        }
    }

    private void SetStatus(string message, bool isError = false)
    {
        SaveStatusText.Text = message;
        SaveStatusText.Foreground = new SolidColorBrush(
            isError ? Color.FromRgb(213, 63, 68) : Color.FromRgb(102, 112, 133));
    }

    private bool TryReadVectorComponents(out Vector3D vector)
    {
        bool xIsValid = TryParseFinite(XValueTextBox.Text, out double x);
        bool yIsValid = TryParseFinite(YValueTextBox.Text, out double y);
        bool zIsValid = TryParseFinite(ZValueTextBox.Text, out double z);

        SetVectorComponentValidity(XValueTextBox, xIsValid);
        SetVectorComponentValidity(YValueTextBox, yIsValid);
        SetVectorComponentValidity(ZValueTextBox, zIsValid);

        vector = new Vector3D(x, y, z);
        return xIsValid && yIsValid && zIsValid;
    }

    private static void SetVectorComponentValidity(TextBox textBox, bool isValid)
    {
        if (isValid)
        {
            textBox.ClearValue(Control.BorderBrushProperty);
        }
        else
        {
            textBox.BorderBrush = new SolidColorBrush(Color.FromRgb(229, 72, 77));
        }
    }

    private static bool TryCalculateVectorLength(Vector3D vector, out double length)
    {
        double maximumComponent = Math.Max(
            Math.Abs(vector.X),
            Math.Max(Math.Abs(vector.Y), Math.Abs(vector.Z)));

        if (maximumComponent == 0.0)
        {
            length = 0.0;
            return true;
        }

        double normalizedX = vector.X / maximumComponent;
        double normalizedY = vector.Y / maximumComponent;
        double normalizedZ = vector.Z / maximumComponent;
        length = maximumComponent * Math.Sqrt(
            normalizedX * normalizedX +
            normalizedY * normalizedY +
            normalizedZ * normalizedZ);
        return double.IsFinite(length);
    }

    private static bool TryParseFinite(string text, out double value)
    {
        const NumberStyles styles = NumberStyles.Float;
        bool parsed = double.TryParse(text, styles, CultureInfo.InvariantCulture, out value) ||
                      double.TryParse(text, styles, CultureInfo.CurrentCulture, out value);
        return parsed && double.IsFinite(value);
    }

    private static bool TryParseNonNegativeFinite(string text, out double value)
    {
        const NumberStyles styles = NumberStyles.Float;
        bool parsed = double.TryParse(text, styles, CultureInfo.InvariantCulture, out value) ||
                      double.TryParse(text, styles, CultureInfo.CurrentCulture, out value);
        return parsed && double.IsFinite(value) && value >= 0.0;
    }

    private static string FormatEditableNumber(double value) =>
        value.ToString("G15", CultureInfo.InvariantCulture);

    private static string FormatInspectorComponent(double value)
    {
        if (Math.Abs(value) < 0.0000005)
        {
            value = 0.0;
        }

        return value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
