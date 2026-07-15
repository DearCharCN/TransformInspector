using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using TransformInspector.Models;
using TransformInspector.Rendering;
using NumericsQuaternion = System.Numerics.Quaternion;

namespace TransformInspector;

public partial class MainWindow
{
    private static readonly Color RotationSurfaceColor = Color.FromArgb(72, 245, 166, 35);
    private static readonly Color RotationEdgeColor = Color.FromRgb(255, 196, 92);
    private static readonly Color RotationAxisColor = Color.FromRgb(255, 115, 92);

    private readonly ObservableCollection<RotationDisplayStrategyViewModel> _rotationStrategies = [];
    private readonly DispatcherTimer _matrixCopyStatusTimer = new()
    {
        Interval = TimeSpan.FromMilliseconds(1300)
    };

    private Vector3D _rotationAxisRaw = new(0, 1, 0);
    private Vector3D _rotationAxis = new(0, 1, 0);
    private Vector3D _rotationStartDirection = new(1, 0, 0);
    private Vector3D _rotationEndDirection = new(1, 0, 0);
    private Vector3D _rotationEulerDegrees;
    private NumericsQuaternion _rotationQuaternion = NumericsQuaternion.Identity;
    private double _rotationAngleDegrees = 45.0;
    private bool _isSynchronizingRotationInputs;
    private bool _rotationAxisEditedSinceNormalization;
    private bool _isRotationCreating;
    private Vector3D _rotationCreationStartDirection = new(1, 0, 0);
    private RotationHandleKind _hoveredRotationHandle;
    private RotationHandleKind _draggedRotationHandle;

    private enum RotationHandleKind
    {
        None,
        StartEdge,
        EndEdge,
        Axis
    }

    private enum RotationInputSource
    {
        None,
        Euler,
        AxisAngle,
        AxisAngleRadians
    }

    private bool IsRotationMode => InspectorTabControl.SelectedIndex == 1;

    private bool IsRotationInteractionActive =>
        _isRotationCreating || _draggedRotationHandle != RotationHandleKind.None;

    private string ActiveCoordinateSystem => IsRotationMode
        ? _config.RotationCoordinateSystem
        : _config.CoordinateSystem;

    private void InitializeRotationFeature()
    {
        RotationStrategiesItemsControl.ItemsSource = _rotationStrategies;
        _matrixCopyStatusTimer.Tick += (_, _) =>
        {
            _matrixCopyStatusTimer.Stop();
            MatrixCopyStatusText.Opacity = 0.0;
        };
    }

    private void LoadRotationFeature()
    {
        _rotationAxisRaw = new Vector3D(
            _config.RotationAxisX,
            _config.RotationAxisY,
            _config.RotationAxisZ);
        _rotationAxis = RotationMath.NormalizeOrDefault(_rotationAxisRaw, new Vector3D(0, 1, 0));
        _rotationAngleDegrees = _config.RotationAngleDegrees;

        Vector3D configuredReference = new(
            _config.RotationReferenceX,
            _config.RotationReferenceY,
            _config.RotationReferenceZ);
        _rotationStartDirection = NormalizeInRotationPlane(configuredReference, _rotationAxis);
        _rotationEndDirection = RotationMath.Rotate(
            _rotationStartDirection,
            _rotationAxis,
            _rotationAngleDegrees);
        _rotationQuaternion = RotationMath.FromAxisAngle(_rotationAxis, _rotationAngleDegrees);
        _rotationEulerDegrees = RotationMath.ToEulerXyzDegrees(_rotationQuaternion);

        foreach (RotationDisplayStrategyConfig strategyConfig in _config.RotationDisplayStrategies)
        {
            AddRotationStrategyViewModel(strategyConfig);
        }

        RotationCoordinateSystemComboBox.SelectedIndex =
            _config.RotationCoordinateSystem == CoordinateSystemNames.LeftHanded ? 1 : 0;
        RotationMatrixDisplayModeComboBox.SelectedIndex =
            _config.RotationMatrixDisplayMode == MatrixDisplayModeNames.Columns ? 1 : 0;
        InspectorTabControl.SelectedIndex =
            _config.ActiveInspectorTab == InspectorTabNames.Rotation ? 1 : 0;

        UpdateRotationStrategyTitles();
        UpdateRotationEmptyStrategyMessage();
        RefreshRotationUi(RotationInputSource.None);
        RefreshRotationStrategyPreviews();
    }

    private void InspectorTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.Source != InspectorTabControl || !_isInitialized)
        {
            return;
        }

        _config.ActiveInspectorTab = IsRotationMode
            ? InspectorTabNames.Rotation
            : InspectorTabNames.Vector;
        ResetViewportInteractions();
        UpdateSceneScale();
        BuildStaticScene();
        RefreshViewportMode();
        UpdateCoordinateBadge();
        ScheduleSave();
        Dispatcher.BeginInvoke(UpdateAxisLabels, DispatcherPriority.Render);
    }

    private void RotationCoordinateSystemComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || RotationCoordinateSystemComboBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        _config.RotationCoordinateSystem = item.Tag as string == CoordinateSystemNames.LeftHanded
            ? CoordinateSystemNames.LeftHanded
            : CoordinateSystemNames.RightHanded;

        if (IsRotationMode)
        {
            BuildStaticScene();
            UpdateRotationModel();
            UpdateCoordinateBadge();
            Dispatcher.BeginInvoke(UpdateAxisLabels, DispatcherPriority.Render);
        }

        ScheduleSave();
    }

    private void RotationMatrixDisplayModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RotationMatrixDisplayModeComboBox.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        _config.RotationMatrixDisplayMode = item.Tag as string == MatrixDisplayModeNames.Columns
            ? MatrixDisplayModeNames.Columns
            : MatrixDisplayModeNames.Rows;
        UpdateRotationMatrixUi();
        ScheduleSave();
    }

    private void EulerComponentTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _isSynchronizingRotationInputs)
        {
            return;
        }

        bool xValid = TryParseFinite(EulerXTextBox.Text, out double x);
        bool yValid = TryParseFinite(EulerYTextBox.Text, out double y);
        bool zValid = TryParseFinite(EulerZTextBox.Text, out double z);
        SetVectorComponentValidity(EulerXTextBox, xValid);
        SetVectorComponentValidity(EulerYTextBox, yValid);
        SetVectorComponentValidity(EulerZTextBox, zValid);

        if (!xValid || !yValid || !zValid)
        {
            SetStatus("欧拉角分量必须是有限数值。", isError: true);
            return;
        }

        _rotationEulerDegrees = new Vector3D(x, y, z);
        NumericsQuaternion quaternion = RotationMath.FromEulerXyzDegrees(_rotationEulerDegrees);
        RotationMath.ToAxisAngle(quaternion, out _rotationAxis, out _rotationAngleDegrees);
        _rotationAxisRaw = _rotationAxis;
        _rotationAxisEditedSinceNormalization = false;
        FinalizeRotationState(RotationInputSource.Euler);
    }

    private void AxisAngleTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitialized || _isSynchronizingRotationInputs)
        {
            return;
        }

        bool xValid = TryParseFinite(AxisXTextBox.Text, out double x);
        bool yValid = TryParseFinite(AxisYTextBox.Text, out double y);
        bool zValid = TryParseFinite(AxisZTextBox.Text, out double z);
        bool sourceIsRadians = sender == AxisRadianTextBox;
        bool angleValid = sourceIsRadians
            ? TryParseFinite(AxisRadianTextBox.Text, out double angleValue)
            : TryParseFinite(AxisAngleTextBox.Text, out angleValue);
        double angleDegrees = sourceIsRadians
            ? angleValue * 180.0 / Math.PI
            : angleValue;
        angleValid = angleValid && double.IsFinite(angleDegrees);
        SetVectorComponentValidity(AxisXTextBox, xValid);
        SetVectorComponentValidity(AxisYTextBox, yValid);
        SetVectorComponentValidity(AxisZTextBox, zValid);
        SetVectorComponentValidity(
            sourceIsRadians ? AxisRadianTextBox : AxisAngleTextBox,
            angleValid);

        if (!xValid || !yValid || !zValid || !angleValid)
        {
            SetStatus("轴角的所有分量必须是有限数值。", isError: true);
            return;
        }

        var rawAxis = new Vector3D(x, y, z);
        if (rawAxis.LengthSquared < 1e-20 || !double.IsFinite(rawAxis.LengthSquared))
        {
            SetVectorComponentValidity(AxisXTextBox, false);
            SetVectorComponentValidity(AxisYTextBox, false);
            SetVectorComponentValidity(AxisZTextBox, false);
            RotationAxisNormalizationHint.Text = "旋转轴不能为零";
            RotationAxisNormalizationHint.Visibility = Visibility.Visible;
            NormalizeAxisButton.IsEnabled = false;
            SetStatus("旋转轴不能为零。", isError: true);
            return;
        }

        _rotationAxisRaw = rawAxis;
        _rotationAxis = rawAxis;
        _rotationAxis.Normalize();
        _rotationAngleDegrees = angleDegrees;
        if (sender == AxisXTextBox || sender == AxisYTextBox || sender == AxisZTextBox)
        {
            _rotationAxisEditedSinceNormalization = true;
        }
        FinalizeRotationState(
            sourceIsRadians
                ? RotationInputSource.AxisAngleRadians
                : RotationInputSource.AxisAngle);
    }

    private void NormalizeAxisButton_Click(object sender, RoutedEventArgs e)
    {
        if (_rotationAxisRaw.LengthSquared < 1e-20)
        {
            return;
        }

        _rotationAxisRaw.Normalize();
        _rotationAxis = _rotationAxisRaw;
        _rotationAxisEditedSinceNormalization = false;
        FinalizeRotationState(RotationInputSource.None);
    }

    private void CopyRotationValueButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        string value = (button.Tag as string) switch
        {
            "EulerX" => EulerXTextBox.Text,
            "EulerY" => EulerYTextBox.Text,
            "EulerZ" => EulerZTextBox.Text,
            "AxisX" => AxisXTextBox.Text,
            "AxisY" => AxisYTextBox.Text,
            "AxisZ" => AxisZTextBox.Text,
            "AxisAngle" => AxisAngleTextBox.Text,
            "AxisRadian" => AxisRadianTextBox.Text,
            "QuaternionX" => QuaternionXTextBox.Text,
            "QuaternionY" => QuaternionYTextBox.Text,
            "QuaternionZ" => QuaternionZTextBox.Text,
            "QuaternionW" => QuaternionWTextBox.Text,
            _ => string.Empty
        };
        CopyToClipboard(value);
    }

    private void MatrixCellButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        CopyToClipboard(button.Content?.ToString() ?? string.Empty);
        MatrixCopyStatusText.Text = $"已复制 {button.Tag}";
        MatrixCopyStatusText.Opacity = 1.0;
        _matrixCopyStatusTimer.Stop();
        _matrixCopyStatusTimer.Start();
    }

    private void AddRotationStrategyButton_Click(object sender, RoutedEventArgs e)
    {
        var strategyConfig = new RotationDisplayStrategyConfig();
        _config.RotationDisplayStrategies.Add(strategyConfig);
        AddRotationStrategyViewModel(strategyConfig);
        UpdateRotationStrategyTitles();
        UpdateRotationEmptyStrategyMessage();
        RefreshRotationStrategyPreviews();
        ScheduleSave();
    }

    private void RemoveRotationStrategyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RotationDisplayStrategyViewModel viewModel })
        {
            return;
        }

        viewModel.StrategyChanged -= RotationStrategyViewModel_StrategyChanged;
        _rotationStrategies.Remove(viewModel);
        _config.RotationDisplayStrategies.Remove(viewModel.Model);
        UpdateRotationStrategyTitles();
        UpdateRotationEmptyStrategyMessage();
        ScheduleSave();
    }

    private void CopyRotationStrategyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: RotationDisplayStrategyViewModel viewModel })
        {
            CopyToClipboard(viewModel.Preview);
        }
    }

    private void AddRotationStrategyViewModel(RotationDisplayStrategyConfig strategyConfig)
    {
        var viewModel = new RotationDisplayStrategyViewModel(strategyConfig);
        viewModel.StrategyChanged += RotationStrategyViewModel_StrategyChanged;
        _rotationStrategies.Add(viewModel);
    }

    private void RotationStrategyViewModel_StrategyChanged(object? sender, EventArgs e) => ScheduleSave();

    private void UpdateRotationStrategyTitles()
    {
        for (int index = 0; index < _rotationStrategies.Count; index++)
        {
            _rotationStrategies[index].Title = $"文本 {index + 1}";
        }
    }

    private void UpdateRotationEmptyStrategyMessage() =>
        RotationEmptyStrategiesText.Visibility = _rotationStrategies.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void FinalizeRotationState(RotationInputSource inputSource)
    {
        _rotationAxis = RotationMath.NormalizeOrDefault(_rotationAxis, new Vector3D(0, 1, 0));
        _rotationStartDirection = NormalizeInRotationPlane(_rotationStartDirection, _rotationAxis);
        _rotationEndDirection = RotationMath.Rotate(
            _rotationStartDirection,
            _rotationAxis,
            _rotationAngleDegrees);
        _rotationEndDirection.Normalize();
        _rotationQuaternion = RotationMath.FromAxisAngle(_rotationAxis, _rotationAngleDegrees);
        _rotationEulerDegrees = RotationMath.ToEulerXyzDegrees(_rotationQuaternion);

        StoreRotationInConfig();
        RefreshRotationUi(inputSource);
        RefreshRotationStrategyPreviews();
        UpdateRotationModel();
        ScheduleSave();
    }

    private void StoreRotationInConfig()
    {
        _config.RotationAxisX = _rotationAxisRaw.X;
        _config.RotationAxisY = _rotationAxisRaw.Y;
        _config.RotationAxisZ = _rotationAxisRaw.Z;
        _config.RotationAngleDegrees = _rotationAngleDegrees;
        _config.RotationReferenceX = _rotationStartDirection.X;
        _config.RotationReferenceY = _rotationStartDirection.Y;
        _config.RotationReferenceZ = _rotationStartDirection.Z;
    }

    private void RefreshRotationUi(RotationInputSource inputSource)
    {
        _isSynchronizingRotationInputs = true;
        try
        {
            if (inputSource != RotationInputSource.Euler)
            {
                EulerXTextBox.Text = FormatRotationComponent(_rotationEulerDegrees.X);
                EulerYTextBox.Text = FormatRotationComponent(_rotationEulerDegrees.Y);
                EulerZTextBox.Text = FormatRotationComponent(_rotationEulerDegrees.Z);
            }

            bool isAxisAngleInput =
                inputSource == RotationInputSource.AxisAngle ||
                inputSource == RotationInputSource.AxisAngleRadians;
            if (!isAxisAngleInput)
            {
                AxisXTextBox.Text = FormatRotationComponent(_rotationAxisRaw.X);
                AxisYTextBox.Text = FormatRotationComponent(_rotationAxisRaw.Y);
                AxisZTextBox.Text = FormatRotationComponent(_rotationAxisRaw.Z);
            }

            if (inputSource != RotationInputSource.AxisAngle)
            {
                AxisAngleTextBox.Text = FormatRotationComponent(_rotationAngleDegrees);
            }

            if (inputSource != RotationInputSource.AxisAngleRadians)
            {
                AxisRadianTextBox.Text = FormatRotationComponent(
                    _rotationAngleDegrees * Math.PI / 180.0);
            }

            QuaternionXTextBox.Text = FormatRotationComponent(_rotationQuaternion.X);
            QuaternionYTextBox.Text = FormatRotationComponent(_rotationQuaternion.Y);
            QuaternionZTextBox.Text = FormatRotationComponent(_rotationQuaternion.Z);
            QuaternionWTextBox.Text = FormatRotationComponent(_rotationQuaternion.W);

            SetVectorComponentValidity(EulerXTextBox, true);
            SetVectorComponentValidity(EulerYTextBox, true);
            SetVectorComponentValidity(EulerZTextBox, true);
            SetVectorComponentValidity(AxisXTextBox, true);
            SetVectorComponentValidity(AxisYTextBox, true);
            SetVectorComponentValidity(AxisZTextBox, true);
            SetVectorComponentValidity(AxisAngleTextBox, true);
            SetVectorComponentValidity(AxisRadianTextBox, true);
        }
        finally
        {
            _isSynchronizingRotationInputs = false;
        }

        UpdateAxisNormalizationState();
        UpdateRotationMatrixUi();
    }

    private void UpdateAxisNormalizationState()
    {
        double axisLength = _rotationAxisRaw.Length;
        bool canNormalize = double.IsFinite(axisLength) && axisLength > 1e-10;
        bool lengthNeedsNormalization = canNormalize && Math.Abs(axisLength - 1.0) > 1e-6;
        bool needsNormalization = canNormalize &&
                                  (_rotationAxisEditedSinceNormalization || lengthNeedsNormalization);
        NormalizeAxisButton.IsEnabled = needsNormalization;
        RotationAxisNormalizationHint.Text = needsNormalization
            ? lengthNeedsNormalization
                ? $"当前旋转轴长度为 {FormatRotationComponent(axisLength)}"
                : "旋转轴已编辑，可点击归一化"
            : "旋转轴长度为 1";
        RotationAxisNormalizationHint.Visibility = needsNormalization
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void UpdateRotationMatrixUi()
    {
        double[,] matrix = RotationMath.ToMatrix(_rotationQuaternion);
        bool transpose = _config.RotationMatrixDisplayMode == MatrixDisplayModeNames.Columns;
        Button[,] buttons =
        {
            { Matrix00Button, Matrix01Button, Matrix02Button },
            { Matrix10Button, Matrix11Button, Matrix12Button },
            { Matrix20Button, Matrix21Button, Matrix22Button }
        };

        for (int row = 0; row < 3; row++)
        {
            for (int column = 0; column < 3; column++)
            {
                double value = transpose ? matrix[column, row] : matrix[row, column];
                buttons[row, column].Content = FormatRotationComponent(value);
            }
        }
    }

    private void RefreshRotationStrategyPreviews()
    {
        var values = new RotationDisplayValues(
            _rotationAxisRaw.X,
            _rotationAxisRaw.Y,
            _rotationAxisRaw.Z,
            _rotationQuaternion.X,
            _rotationQuaternion.Y,
            _rotationQuaternion.Z,
            _rotationQuaternion.W,
            _rotationAngleDegrees,
            _rotationAngleDegrees * Math.PI / 180.0,
            _rotationEulerDegrees.X,
            _rotationEulerDegrees.Y,
            _rotationEulerDegrees.Z);

        foreach (RotationDisplayStrategyViewModel strategy in _rotationStrategies)
        {
            strategy.SetValues(values);
        }
    }

    private void RefreshViewportMode()
    {
        if (IsRotationMode)
        {
            VectorVisual.Content = null;
            VectorHandleVisual.Content = null;
            UpdateRotationModel();
            ViewportModeText.Text = "当前旋转";
            ViewportLegendDot.Fill = new SolidColorBrush(RotationEdgeColor);
            ViewportInteractionHintText.Text =
                "右键拖拽：创建旋转   ·   左键拖拽端点：调整旋转   ·   空白区域左键拖拽：旋转视角";
        }
        else
        {
            RotationVisual.Content = null;
            RotationHandleVisual.Content = null;
            UpdateVectorModel();
            ViewportModeText.Text = "当前向量";
            ViewportLegendDot.Fill = Brushes.White;
            ViewportInteractionHintText.Text =
                "拖拽向量端点：旋转向量   ·   空白区域左键拖拽：旋转坐标系";
        }
    }

    private void UpdateRotationModel()
    {
        if (!IsRotationMode)
        {
            RotationVisual.Content = null;
            RotationHandleVisual.Content = null;
            return;
        }

        var group = new Model3DGroup();
        double radius = RotationDiagramRadius;
        double edgeRadius = _axisLength * 0.012;
        double visualAngle = GetVisualRotationAngle(_rotationAngleDegrees);
        int segmentCount = Math.Clamp((int)Math.Ceiling(Math.Abs(visualAngle) / 5.0), 2, 96);
        var rimPoints = new List<Point3D>(segmentCount + 1);

        for (int index = 0; index <= segmentCount; index++)
        {
            double interpolation = index / (double)segmentCount;
            Vector3D logicalDirection = RotationMath.Rotate(
                _rotationStartDirection,
                _rotationAxis,
                visualAngle * interpolation);
            Vector3D worldPoint = LogicalToWorld(logicalDirection * radius);
            rimPoints.Add(new Point3D(worldPoint.X, worldPoint.Y, worldPoint.Z));
        }

        Point3D origin = new(0, 0, 0);
        group.Children.Add(MeshFactory.CreateTriangleFan(origin, rimPoints, RotationSurfaceColor));
        group.Children.Add(MeshFactory.CreateCylinder(origin, rimPoints[0], edgeRadius, RotationEdgeColor, 16));
        group.Children.Add(MeshFactory.CreateCylinder(origin, rimPoints[^1], edgeRadius, RotationEdgeColor, 16));

        for (int index = 0; index < rimPoints.Count - 1; index++)
        {
            group.Children.Add(MeshFactory.CreateCylinder(
                rimPoints[index],
                rimPoints[index + 1],
                edgeRadius * 0.8,
                RotationEdgeColor,
                10));
        }

        Vector3D worldAxis = LogicalToWorld(_rotationAxis);
        Point3D negativeAxisEnd = origin - worldAxis * (_axisLength * 0.72);
        Point3D positiveAxisEnd = origin + worldAxis * (_axisLength * 0.92);
        group.Children.Add(MeshFactory.CreateCylinder(
            origin,
            negativeAxisEnd,
            edgeRadius * 0.7,
            Color.FromArgb(140, 198, 108, 255),
            14));
        group.Children.Add(MeshFactory.CreateArrow(
            origin,
            positiveAxisEnd,
            edgeRadius,
            RotationAxisColor,
            0.18));

        RotationVisual.Content = group;
        UpdateRotationHandleModel();
    }

    private double RotationDiagramRadius => _axisLength * 0.72;

    private static double GetVisualRotationAngle(double angleDegrees)
    {
        double visualAngle = angleDegrees % 360.0;
        if (Math.Abs(visualAngle) < 1e-9 && Math.Abs(angleDegrees) > 1e-9)
        {
            return Math.Sign(angleDegrees) * 360.0;
        }

        return visualAngle;
    }

    private void UpdateRotationHandleHover(Point pointer)
    {
        RotationHandleKind nearestHandle = RotationHandleKind.None;
        double nearestDistance = EndpointHitRadius;
        Point nearestPoint = default;

        foreach (RotationHandleKind handle in new[]
                 {
                     RotationHandleKind.StartEdge,
                     RotationHandleKind.EndEdge,
                     RotationHandleKind.Axis
                 })
        {
            Vector3D logicalPoint = GetRotationHandleLogicalPoint(handle);
            Vector3D worldPoint = LogicalToWorld(logicalPoint);
            if (!TryProject(new Point3D(worldPoint.X, worldPoint.Y, worldPoint.Z), out Point projected))
            {
                continue;
            }

            double distance = (pointer - projected).Length;
            if (distance <= nearestDistance)
            {
                nearestDistance = distance;
                nearestHandle = handle;
                nearestPoint = projected;
            }
        }

        _hoveredRotationHandle = nearestHandle;
        if (nearestHandle != RotationHandleKind.None)
        {
            ShowEndpointEditor(
                nearestHandle switch
                {
                    RotationHandleKind.StartEdge => EndpointEditorTarget.RotationStartEdge,
                    RotationHandleKind.EndEdge => EndpointEditorTarget.RotationEndEdge,
                    RotationHandleKind.Axis => EndpointEditorTarget.RotationAxis,
                    _ => EndpointEditorTarget.None
                },
                nearestPoint);
        }
        else
        {
            HandleEndpointEditorPointerDeparture(pointer);
        }
        ViewportHost.Cursor = nearestHandle == RotationHandleKind.None ? Cursors.SizeAll : Cursors.Hand;
        UpdateRotationHandleModel();
    }

    private void UpdateRotationHandleModel()
    {
        RotationHandleKind visibleHandle = _draggedRotationHandle != RotationHandleKind.None
            ? _draggedRotationHandle
            : _hoveredRotationHandle;
        if (visibleHandle == RotationHandleKind.None &&
            EndpointEditorPanel.Visibility == Visibility.Visible)
        {
            visibleHandle = _endpointEditorTarget switch
            {
                EndpointEditorTarget.RotationStartEdge => RotationHandleKind.StartEdge,
                EndpointEditorTarget.RotationEndEdge => RotationHandleKind.EndEdge,
                EndpointEditorTarget.RotationAxis => RotationHandleKind.Axis,
                _ => RotationHandleKind.None
            };
        }
        if (!IsRotationMode || visibleHandle == RotationHandleKind.None)
        {
            RotationHandleVisual.Content = null;
            return;
        }

        Vector3D logicalPoint = GetRotationHandleLogicalPoint(visibleHandle);
        Vector3D worldPoint = LogicalToWorld(logicalPoint);
        RotationHandleVisual.Content = MeshFactory.CreateSphere(
            new Point3D(worldPoint.X, worldPoint.Y, worldPoint.Z),
            _axisLength * 0.035,
            OriginMarkerColor,
            18,
            10);
    }

    private Vector3D GetRotationHandleLogicalPoint(RotationHandleKind handle) => handle switch
    {
        RotationHandleKind.StartEdge => _rotationStartDirection * RotationDiagramRadius,
        RotationHandleKind.EndEdge => _rotationEndDirection * RotationDiagramRadius,
        RotationHandleKind.Axis => _rotationAxis * (_axisLength * 0.92),
        _ => new Vector3D()
    };

    private void BeginRotationHandleDrag()
    {
        HideEndpointEditor();
        _draggedRotationHandle = _hoveredRotationHandle;
        ViewportHost.Cursor = Cursors.Hand;
        UpdateRotationHandleModel();
    }

    private void RotateRotationHandleFromPointer(Point previousPointer, Point currentPointer)
    {
        if (_draggedRotationHandle == RotationHandleKind.None)
        {
            return;
        }

        switch (_draggedRotationHandle)
        {
            case RotationHandleKind.StartEdge:
            {
                Vector3D candidate = RotateLogicalVectorByPointerDelta(
                    _rotationStartDirection,
                    previousPointer,
                    currentPointer);
                if (TryGetOrthogonalViewLockedAxis(out Vector3D lockedAxis) &&
                    Math.Abs(Vector3D.DotProduct(_rotationAxis, lockedAxis)) >= 0.995)
                {
                    candidate = PreserveLockedAxisComponent(
                        candidate,
                        _rotationStartDirection,
                        lockedAxis);
                }
                Vector3D projected = RotationMath.ProjectOntoPlane(candidate, _rotationAxis);
                if (projected.LengthSquared > 1e-12)
                {
                    projected.Normalize();
                    _rotationStartDirection = projected;
                    _rotationAngleDegrees = RotationMath.SignedAngleDegrees(
                        _rotationStartDirection,
                        _rotationEndDirection,
                        _rotationAxis);
                }
                break;
            }
            case RotationHandleKind.EndEdge:
            {
                Vector3D candidate = RotateLogicalVectorByPointerDelta(
                    _rotationEndDirection,
                    previousPointer,
                    currentPointer);
                if (TryGetOrthogonalViewLockedAxis(out Vector3D lockedAxis) &&
                    Math.Abs(Vector3D.DotProduct(_rotationAxis, lockedAxis)) >= 0.995)
                {
                    candidate = PreserveLockedAxisComponent(
                        candidate,
                        _rotationEndDirection,
                        lockedAxis);
                }
                Vector3D projected = RotationMath.ProjectOntoPlane(candidate, _rotationAxis);
                if (projected.LengthSquared > 1e-12)
                {
                    projected.Normalize();
                    _rotationEndDirection = projected;
                    _rotationAngleDegrees = RotationMath.SignedAngleDegrees(
                        _rotationStartDirection,
                        _rotationEndDirection,
                        _rotationAxis);
                }
                break;
            }
            case RotationHandleKind.Axis:
            {
                Vector3D newAxis = RotateLogicalVectorByPointerDelta(
                    _rotationAxis,
                    previousPointer,
                    currentPointer);
                if (TryGetOrthogonalViewLockedAxis(out Vector3D lockedAxis))
                {
                    newAxis = PreserveLockedAxisComponent(
                        newAxis,
                        _rotationAxis,
                        lockedAxis);
                }
                newAxis.Normalize();
                Vector3D projectedStart = RotationMath.ProjectOntoPlane(_rotationStartDirection, newAxis);
                Vector3D projectedEnd = RotationMath.ProjectOntoPlane(_rotationEndDirection, newAxis);
                if (projectedStart.LengthSquared < 1e-12 || projectedEnd.LengthSquared < 1e-12)
                {
                    projectedStart = RotationMath.FindPerpendicular(newAxis);
                    projectedEnd = RotationMath.Rotate(projectedStart, newAxis, _rotationAngleDegrees);
                }
                projectedStart.Normalize();
                projectedEnd.Normalize();
                _rotationAxis = newAxis;
                _rotationAxisRaw = newAxis;
                _rotationAxisEditedSinceNormalization = false;
                _rotationStartDirection = projectedStart;
                _rotationEndDirection = projectedEnd;
                _rotationAngleDegrees = RotationMath.SignedAngleDegrees(
                    projectedStart,
                    projectedEnd,
                    newAxis);
                break;
            }
        }

        FinalizeRotationState(RotationInputSource.None);
    }

    private Vector3D RotateLogicalVectorByPointerDelta(
        Vector3D logicalVector,
        Point previousPointer,
        Point currentPointer)
    {
        Vector3D previousArcball = MapPointerToArcball(previousPointer);
        Vector3D currentArcball = MapPointerToArcball(currentPointer);
        Vector3D rotationAxis = Vector3D.CrossProduct(previousArcball, currentArcball);
        double axisLength = rotationAxis.Length;
        if (axisLength < 1e-8)
        {
            return logicalVector;
        }

        rotationAxis /= axisLength;
        double dot = Math.Clamp(Vector3D.DotProduct(previousArcball, currentArcball), -1.0, 1.0);
        var quaternion = new System.Windows.Media.Media3D.Quaternion(
            rotationAxis,
            Math.Acos(dot) * 180.0 / Math.PI);
        Matrix3D matrix = Matrix3D.Identity;
        matrix.Rotate(quaternion);
        Vector3D worldVector = LogicalToWorld(logicalVector);
        return WorldToLogical(matrix.Transform(worldVector));
    }

    private void ViewportHost_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsRotationMode)
        {
            return;
        }

        ViewportHost.Focus();
        HideEndpointEditor();
        _previousMousePosition = e.GetPosition(ViewportHost);
        Vector3D worldStart = MapPointerToArcball(_previousMousePosition);
        _rotationCreationStartDirection = WorldToLogical(worldStart);
        _rotationCreationStartDirection.Normalize();
        _rotationStartDirection = _rotationCreationStartDirection;
        _rotationEndDirection = _rotationCreationStartDirection;
        _rotationAngleDegrees = 0.0;
        _isRotationCreating = true;
        _hoveredRotationHandle = RotationHandleKind.None;
        RotationHandleVisual.Content = null;
        ViewportHost.Cursor = Cursors.Cross;
        ViewportHost.CaptureMouse();
        FinalizeRotationState(RotationInputSource.None);
        e.Handled = true;
    }

    private void UpdateRotationCreation(Point currentPointer)
    {
        Vector3D currentWorldDirection = MapPointerToArcball(currentPointer);
        Vector3D currentDirection = WorldToLogical(currentWorldDirection);
        currentDirection.Normalize();
        Vector3D cross = Vector3D.CrossProduct(_rotationCreationStartDirection, currentDirection);
        double sine = cross.Length;
        if (sine < 1e-5)
        {
            return;
        }

        cross.Normalize();
        double cosine = Math.Clamp(
            Vector3D.DotProduct(_rotationCreationStartDirection, currentDirection),
            -1.0,
            1.0);
        _rotationAxis = cross;
        _rotationAxisRaw = cross;
        _rotationAxisEditedSinceNormalization = false;
        _rotationStartDirection = _rotationCreationStartDirection;
        _rotationEndDirection = currentDirection;
        _rotationAngleDegrees = Math.Atan2(sine, cosine) * 180.0 / Math.PI;
        FinalizeRotationState(RotationInputSource.None);
    }

    private void ViewportHost_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isRotationCreating)
        {
            return;
        }

        _isRotationCreating = false;
        if (Mouse.Captured == ViewportHost)
        {
            ViewportHost.ReleaseMouseCapture();
        }
        UpdateRotationHandleHover(e.GetPosition(ViewportHost));
        e.Handled = true;
    }

    private void EndRotationInteractions()
    {
        _isRotationCreating = false;
        _draggedRotationHandle = RotationHandleKind.None;
        _hoveredRotationHandle = RotationHandleKind.None;
        RotationHandleVisual.Content = null;
    }

    private void ResetViewportInteractions()
    {
        _isCameraDragging = false;
        _isVectorDragging = false;
        _isVectorHandleHovered = false;
        VectorHandleVisual.Content = null;
        EndRotationInteractions();
        if (Mouse.Captured == ViewportHost)
        {
            ViewportHost.ReleaseMouseCapture();
        }
        ViewportHost.Cursor = Cursors.Arrow;
        HideEndpointEditor();
    }

    private static Vector3D NormalizeInRotationPlane(Vector3D direction, Vector3D axis)
    {
        Vector3D projected = RotationMath.ProjectOntoPlane(direction, axis);
        if (projected.LengthSquared < 1e-12)
        {
            return RotationMath.FindPerpendicular(axis);
        }

        projected.Normalize();
        return projected;
    }

    private static string FormatRotationComponent(double value)
    {
        if (Math.Abs(value) < 0.0000005)
        {
            value = 0.0;
        }

        return value.ToString("0.######", CultureInfo.InvariantCulture);
    }
}
