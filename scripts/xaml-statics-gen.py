#!/usr/bin/env python3
"""Generate dlls/windows.ui.xaml/statics_gen.c: the static interfaces of Windows.UI.Xaml classes that are made only of
dependency property getters and attached property accessors, from Windows metadata.

Usage: xaml-statics-gen.py WINDOWS.WINMD WINE_SOURCE_DIR > statics_gen.c

Every <Class>Statics interface of a Windows.UI.Xaml.* class that no vtable in the tree implements yet is generated:
  get_<Name>Property        the built-in DependencyProperty <Class>.<Name> (dp_builtin), which DependencyObject's
                            GetValue/SetValue and the markup engine use;
  Get<Name>(target, value)  an attached property's value: what the markup engine has for <Class>.<Name> or, for one it
  Set<Name>(target, value)  doesn't know, what the app set (dp_attached), boxed as a PropertyValue;
anything else returns E_NOTIMPL. xaml_generated_statics() adds them to a class's activation factory (main.c), and the
script's --classes output lists the classes to register in classes.idl that have no factory yet.
Run it again when an interface gets its own implementation elsewhere: it is then left out.
"""
import importlib.util, os, re, struct, sys, collections

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
from winmd2idl import Metadata, WinRT, attr_string   # noqa: E402

spec = importlib.util.spec_from_file_location('cov', os.path.join(HERE, 'winrt-coverage.py'))
cov = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cov)

# methods a file of the DLL does: (interface, method) -> its function, which takes the method's arguments
HAND = {('IStoryboardStatics', 'SetTarget'): 'storyboard_set_target',
        ('IXamlBindingHelperStatics', 'SuspendRendering'): 'xaml_binding_suspend_rendering',
        ('IXamlBindingHelperStatics', 'ResumeRendering'): 'xaml_binding_resume_rendering',
        ('IItemsControlStatics', 'GetItemsOwner'): 'items_get_items_owner',
        ('IItemsControlStatics', 'ItemsControlFromItemContainer'): 'items_from_container'}
# instance methods a file of the DLL does: (interface, method) -> its function, which takes the object (the tear-off's
# outer) and the method's arguments
MEMBER_HAND = {('IControl', 'Focus'): 'control_focus', ('IControl', 'get_FocusState'): 'control_get_focus_state',
               ('IControl', 'ApplyTemplate'): 'control_apply_template',
               ('ITextBox8', 'Undo'): 'textbox_undo', ('ITextBox8', 'Redo'): 'textbox_redo',
               ('ITextBox8', 'PasteFromClipboard'): 'textbox_paste', ('ITextBox8', 'CopySelectionToClipboard'): 'textbox_copy',
               ('ITextBox8', 'CutSelectionToClipboard'): 'textbox_cut', ('ITextBox8', 'ClearUndoRedoHistory'): 'textbox_clear_history',
               ('ITextBox8', 'get_CanUndo'): 'textbox_can_undo', ('ITextBox8', 'get_CanRedo'): 'textbox_can_redo',
               ('IPasswordBox5', 'PasteFromClipboard'): 'textbox_paste',
               ('IRichEditBox', 'get_Document'): 'rich_edit_get_document',
               ('IRichEditBox8', 'get_TextDocument'): 'rich_edit_get_document',
               ('IListBox', 'ScrollIntoView'): 'list_box_scroll_into_view', ('IListBox', 'SelectAll'): 'list_box_select_all',
               ('IListViewBase4', 'SelectRange'): 'list_view_select_range',
               ('IListViewBase4', 'DeselectRange'): 'list_view_deselect_range',
               ('INavigationView', 'MenuItemFromContainer'): 'navigation_view_item_from_container',
               ('INavigationView', 'ContainerFromMenuItem'): 'navigation_view_container_from_item',
               ('ISemanticZoom', 'ToggleActiveView'): 'semantic_zoom_toggle',
               ('ITextBlock7', 'CopySelectionToClipboard'): 'text_block_copy',
               ('IHub', 'ScrollToSection'): 'hub_scroll_to_section',
               ('IConnectedAnimationService', 'PrepareToAnimate'): 'connected_prepare',
               ('IConnectedAnimationService', 'GetAnimation'): 'connected_get',
               ('IConnectedAnimation', 'TryStart'): 'connected_try_start', ('IConnectedAnimation', 'Cancel'): 'connected_cancel',
               ('IMenuFlyout', 'get_Items'): 'menu_get_items', ('IMenuFlyoutSubItem', 'get_Items'): 'menu_get_items',
               ('IRichTextBlock', 'Focus'): 'element_focus_member', ('IRichTextBlockOverflow', 'Focus'): 'element_focus_member',
               ('ISettingsFlyout', 'Show'): 'settings_flyout_show',
               ('ISettingsFlyout', 'ShowIndependent'): 'settings_flyout_show_independent',
               ('ISettingsFlyout', 'Hide'): 'settings_flyout_hide',
               ('IXamlUICommand', 'NotifyCanExecuteChanged'): 'uicommand_notify_can_execute_changed'}
# methods whose whole work is a line or two (often accepting what Wine has nothing to do for): the body, with {result}
# the out parameter, {0}, {1}... the others
_OK = 'return S_OK;'
CODE = {
        ('IAutomationPeerStatics', 'ListenerExists'): '*{result} = FALSE;   /* no screen reader listens */\n    return S_OK;',
        ('IAutomationPeerStatics3', 'GenerateRawElementProviderRuntimeId'):
            'static LONG next;\n    UINT32 id[2] = {{ 0x77696e65, (UINT32)InterlockedIncrement( &next ) }};\n'
            '    memcpy( {result}, id, sizeof(id) );\n    return S_OK;',
        ('IMapTileBitmapRequest', 'GetDeferral'): 'return deferral_done_create( &{result_iid}, {result} );',
        ('IMapTileUriRequest', 'GetDeferral'): 'return deferral_done_create( &{result_iid}, {result} );',
        ('IWebViewWebResourceRequestedEventArgs', 'GetDeferral'): 'return deferral_done_create( &{result_iid}, {result} );',
        ('IGeometryStatics', 'get_StandardFlatteningTolerance'): '*{result} = 0.25;\n    return S_OK;',
        ('ITextPointer', 'GetCharacterRect'): 'memset( {result}, 0, sizeof(*{result}) );\n    return S_OK;',
        ('ITextPointer', 'GetPositionAtOffset'): 'IInspectable_AddRef( (*{result} = GEN_TARGET) );\n    return S_OK;',
        ('ISvgImageSource', 'SetSourceAsync'): 'return async_done_int_create( &{result_iid}, 0, {result} );',
        ('IMapControl2', 'StartContinuousRotate'): _OK,
        ('IMapControl2', 'StartContinuousTilt'): _OK,
        ('IMapControl2', 'StartContinuousZoom'): _OK,
        ('IMapControl2', 'StopContinuousRotate'): _OK,
        ('IMapControl2', 'StopContinuousTilt'): _OK,
        ('IMapControl2', 'StopContinuousZoom'): _OK,
        ('IMapControl2', 'TryRotateAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TryRotateToAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TrySetSceneAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TrySetSceneWithAnimationAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TryTiltAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TryTiltToAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TryZoomInAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TryZoomOutAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl2', 'TryZoomToAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl5', 'StartContinuousPan'): _OK,
        ('IMapControl5', 'StopContinuousPan'): _OK,
        ('IMapControl5', 'TryPanAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl5', 'TryPanToAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl', 'TrySetViewBoundsAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl', 'TrySetViewWithCenterAndZoomAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl', 'TrySetViewWithCenterAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl', 'TrySetViewWithCenterZoomHeadingAndPitchAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapControl', 'TrySetViewWithCenterZoomHeadingPitchAndAnimationAsync'): 'return async_done_create( &{result_iid}, NULL, TRUE, TRUE, {result} );',
        ('IMapTileSource2', 'Pause'): _OK,
        ('IMapTileSource2', 'Play'): _OK,
        ('IMapTileSource2', 'Stop'): _OK,
       
        ('IScrollContentPresenter', 'LineUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 0, -1 );',
        ('IScrollContentPresenter', 'LineDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 0, 1 );',
        ('IScrollContentPresenter', 'LineLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 0, -1 );',
        ('IScrollContentPresenter', 'LineRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 0, 1 );',
        ('IScrollContentPresenter', 'MouseWheelUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 1, -1 );',
        ('IScrollContentPresenter', 'MouseWheelDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 1, 1 );',
        ('IScrollContentPresenter', 'MouseWheelLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 1, -1 );',
        ('IScrollContentPresenter', 'MouseWheelRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 1, 1 );',
        ('IScrollContentPresenter', 'PageUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 2, -1 );',
        ('IScrollContentPresenter', 'PageDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 2, 1 );',
        ('IScrollContentPresenter', 'PageLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 2, -1 );',
        ('IScrollContentPresenter', 'PageRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 2, 1 );',
        ('IScrollContentPresenter', 'SetHorizontalOffset'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 3, {0} );',
        ('IScrollContentPresenter', 'SetVerticalOffset'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 3, {0} );',
        ('IScrollContentPresenter', 'MakeVisible'): '*{result} = {1};\n    return scroll_info_make_visible( {0} );',
        ('ICarouselPanel', 'LineUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 0, -1 );',
        ('ICarouselPanel', 'LineDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 0, 1 );',
        ('ICarouselPanel', 'LineLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 0, -1 );',
        ('ICarouselPanel', 'LineRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 0, 1 );',
        ('ICarouselPanel', 'MouseWheelUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 1, -1 );',
        ('ICarouselPanel', 'MouseWheelDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 1, 1 );',
        ('ICarouselPanel', 'MouseWheelLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 1, -1 );',
        ('ICarouselPanel', 'MouseWheelRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 1, 1 );',
        ('ICarouselPanel', 'PageUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 2, -1 );',
        ('ICarouselPanel', 'PageDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 2, 1 );',
        ('ICarouselPanel', 'PageLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 2, -1 );',
        ('ICarouselPanel', 'PageRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 2, 1 );',
        ('ICarouselPanel', 'SetHorizontalOffset'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 3, {0} );',
        ('ICarouselPanel', 'SetVerticalOffset'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 3, {0} );',
        ('ICarouselPanel', 'MakeVisible'): '*{result} = {1};\n    return scroll_info_make_visible( {0} );',
        ('IOrientedVirtualizingPanel', 'LineUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 0, -1 );',
        ('IOrientedVirtualizingPanel', 'LineDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 0, 1 );',
        ('IOrientedVirtualizingPanel', 'LineLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 0, -1 );',
        ('IOrientedVirtualizingPanel', 'LineRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 0, 1 );',
        ('IOrientedVirtualizingPanel', 'MouseWheelUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 1, -1 );',
        ('IOrientedVirtualizingPanel', 'MouseWheelDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 1, 1 );',
        ('IOrientedVirtualizingPanel', 'MouseWheelLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 1, -1 );',
        ('IOrientedVirtualizingPanel', 'MouseWheelRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 1, 1 );',
        ('IOrientedVirtualizingPanel', 'PageUp'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 2, -1 );',
        ('IOrientedVirtualizingPanel', 'PageDown'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 2, 1 );',
        ('IOrientedVirtualizingPanel', 'PageLeft'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 2, -1 );',
        ('IOrientedVirtualizingPanel', 'PageRight'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 2, 1 );',
        ('IOrientedVirtualizingPanel', 'SetHorizontalOffset'): 'return scroll_info_scroll( GEN_TARGET, FALSE, 3, {0} );',
        ('IOrientedVirtualizingPanel', 'SetVerticalOffset'): 'return scroll_info_scroll( GEN_TARGET, TRUE, 3, {0} );',
        ('IOrientedVirtualizingPanel', 'MakeVisible'): '*{result} = {1};\n    return scroll_info_make_visible( {0} );',
        ('ITreeView', 'Expand'): 'return tree_view_expand( GEN_TARGET, {0}, TRUE );',
        ('ITreeView', 'Collapse'): 'return tree_view_expand( GEN_TARGET, {0}, FALSE );',
        ('IRenderTargetBitmap', 'RenderAsync'): 'return render_target_render( GEN_TARGET, {0}, 0, 0, {result} );',
        ('IRenderTargetBitmap', 'RenderToSizeAsync'): 'return render_target_render( GEN_TARGET, {0}, {1}, {2}, {result} );',
        ('IRenderTargetBitmap', 'GetPixelsAsync'): 'INT32 width = 0, height = 0;\n    gen_IRenderTargetBitmap_get_PixelWidth( iface, &width );\n    gen_IRenderTargetBitmap_get_PixelHeight( iface, &height );\n    return render_target_get_pixels( width, height, &{result_iid}, {result} );',
        ('IUIElement3', 'StartDragAsync'): 'return async_done_int_create( &{result_iid}, 0, {result} );',
       ('IAutoSuggestBoxTextChangedEventArgs', 'CheckCurrent'): '*{result} = TRUE;\n    return S_OK;',
        ('ICalendarView', 'SetDisplayDate'): _OK, ('ICalendarView', 'SetYearDecadeDisplayDimensions'): _OK,
        ('ICalendarDatePicker', 'SetDisplayDate'): _OK, ('ICalendarDatePicker', 'SetYearDecadeDisplayDimensions'): _OK,
        ('ICalendarViewDayItem', 'SetDensityColors'): _OK, ('IControl4', 'RemoveFocusEngagement'): _OK,
        ('IListViewBase2', 'SetDesiredContainerUpdateDuration'): _OK,
        ('IListViewBase5', 'IsDragSource'): '*{result} = FALSE;\n    return S_OK;',
        ('IMediaTransportControls3', 'Show'): _OK, ('IMediaTransportControls3', 'Hide'): _OK,
        ('IParallaxView', 'RefreshAutomaticHorizontalOffsets'): _OK, ('IParallaxView', 'RefreshAutomaticVerticalOffsets'): _OK,
        ('IThumb', 'CancelDrag'): _OK, ('IRefreshContainer', 'RequestRefresh'): _OK, ('IRefreshVisualizer', 'RequestRefresh'): _OK,
        ('ISwipeControl', 'Close'): _OK, ('ITreeView', 'SelectAll'): _OK,
        ('IXamlUICommand', 'NotifyCanExecuteChanged'): _OK,
        ('IUIElement9', 'StartAnimation'): _OK, ('IUIElement9', 'StopAnimation'): _OK,
        ('IUIElement2', 'CancelDirectManipulations'): '*{result} = TRUE;\n    return S_OK;',
        ('IRichTextBlock', 'SelectAll'): _OK, ('IRichTextBlock6', 'CopySelectionToClipboard'): _OK,
        ('IBindingExpression', 'UpdateSource'): _OK,
        ('IContainerContentChangingEventArgs', 'RegisterUpdateCallback'): _OK,
        ('IContainerContentChangingEventArgs', 'RegisterUpdateCallbackWithPhase'): _OK,
        ('IUIElementStatics3', 'TryStartDirectManipulation'): '*{result} = FALSE;\n    return S_OK;',
        ('IUIElementStatics8', 'RegisterAsScrollPort'): _OK,
        ('IDatePickerFlyout', 'ShowAtAsync'): 'return picker_show_at( GEN_TARGET, &{result_iid}, 0, {result} );',
        ('ITimePickerFlyout', 'ShowAtAsync'): 'return picker_show_at( GEN_TARGET, &{result_iid}, 0, {result} );',
        ('IListPickerFlyout', 'ShowAtAsync'): 'return picker_show_at( GEN_TARGET, &{result_iid}, 1, {result} );',
        ('IPickerFlyout', 'ShowAtAsync'): 'return picker_show_at( GEN_TARGET, &{result_iid}, 2, {result} );',
        ('IMenuFlyout2', 'ShowAt'): 'return menu_flyout_show_at( GEN_TARGET, {0}, {1}.X, {1}.Y );',
        ('IConnectedAnimation2', 'TryStartWithCoordinatedElements'): 'return connected_try_start( GEN_TARGET, {0}, {result} );',
        ('IConnectedAnimation2', 'SetAnimationComponent'): _OK,
        ('ICalendarViewDayItemChangingEventArgs', 'RegisterUpdateCallback'): _OK,
        ('ICalendarViewDayItemChangingEventArgs', 'RegisterUpdateCallbackWithPhase'): _OK,
        ('ISearchBox', 'SetLocalContentSuggestionSettings'): _OK,
        ('IWebViewBrush', 'Redraw'): _OK, ('IWebViewBrush', 'SetSource'): _OK,
        ('IWebViewPermissionRequest', 'Allow'): _OK, ('IWebViewPermissionRequest', 'Deny'): _OK,
        ('IWebViewPermissionRequest', 'Defer'): _OK,
        ('IWebViewDeferredPermissionRequest', 'Allow'): _OK, ('IWebViewDeferredPermissionRequest', 'Deny'): _OK,
        ('IPrintDocument', 'AddPage'): _OK, ('IPrintDocument', 'AddPagesComplete'): _OK,
        ('IPrintDocument', 'SetPreviewPageCount'): _OK, ('IPrintDocument', 'SetPreviewPage'): _OK,
        ('IPrintDocument', 'InvalidatePreview'): _OK,
        ('IRichTextBlock', 'Select'): _OK,
        ('IRichTextBlock', 'GetPositionFromPoint'): '*{result} = NULL;\n    return S_OK;',
        ('IRichTextBlockOverflow', 'GetPositionFromPoint'): '*{result} = NULL;\n    return S_OK;',
        ('ITreeView2', 'NodeFromContainer'): '*{result} = NULL;\n    return S_OK;',
        ('ITreeView2', 'ContainerFromNode'): '*{result} = NULL;\n    return S_OK;',
        ('ITreeView2', 'ItemFromContainer'): '*{result} = NULL;\n    return S_OK;',
        ('ITreeView2', 'ContainerFromItem'): '*{result} = NULL;\n    return S_OK;',
        ('IFocusManagerGotFocusEventArgs', 'get_CorrelationId'): 'memset( {result}, 0, sizeof(*{result}) );\n    return S_OK;',
        ('IFocusManagerLostFocusEventArgs', 'get_CorrelationId'): 'memset( {result}, 0, sizeof(*{result}) );\n    return S_OK;',
        ('IXamlSourceFocusNavigationRequest', 'get_CorrelationId'): 'memset( {result}, 0, sizeof(*{result}) );\n    return S_OK;',
        ('IUnhandledExceptionEventArgs', 'get_Exception'): '*{result} = E_UNEXPECTED;\n    return S_OK;',
        ('IGeometryStatics', 'get_StandardFlatteningTolerance'): '*{result} = 0.25;\n    return S_OK;',
        ('IFrame5', 'NavigateToType'):
            '__x_ABI_CWindows_CUI_CXaml_CInterop_CTypeName name = {{ {0}.Name, {0}.Kind }};\n    IFrame *frame;\n    HRESULT hr;\n'
            '    if (FAILED(hr = IInspectable_QueryInterface( GEN_TARGET, &IID_IFrame, (void **)&frame ))) return hr;\n'
            '    hr = IFrame_Navigate( frame, name, {1}, {result} );\n    IFrame_Release( frame );\n    return hr;'}
# the values Windows gives properties nothing has set, where they aren't zero (Boolean, Int32 or Double)
DEFAULTS = {('SemanticZoom', 'IsZoomedInViewActive'): True, ('SemanticZoom', 'CanChangeViews'): True,
            ('SemanticZoom', 'IsZoomOutButtonEnabled'): True,
            ('NavigationView', 'IsPaneOpen'): True, ('NavigationView', 'IsSettingsVisible'): True,
            ('NavigationView', 'IsPaneToggleButtonVisible'): True, ('NavigationView', 'AlwaysShowHeader'): True,
            ('NavigationView', 'IsPaneVisible'): True,
            ('NavigationView', 'OpenPaneLength'): 320.0, ('NavigationView', 'CompactPaneLength'): 48.0,
            ('NavigationView', 'CompactModeThresholdWidth'): 641.0, ('NavigationView', 'ExpandedModeThresholdWidth'): 1008.0,
            ('SplitView', 'OpenPaneLength'): 320.0, ('SplitView', 'CompactPaneLength'): 48.0,
            ('Pivot', 'IsHeaderItemsCarouselEnabled'): True, ('FlipView', 'UseTouchAnimationsForAllNavigation'): True,
            ('RatingControl', 'MaxRating'): 5, ('RatingControl', 'IsClearEnabled'): True,
            ('RatingControl', 'InitialSetValue'): 1, ('RatingControl', 'Value'): -1.0,
            ('CalendarView', 'IsTodayHighlighted'): True, ('CalendarView', 'IsGroupLabelVisible'): True,
            ('CalendarView', 'NumberOfWeeksInView'): 6,
            ('CalendarDatePicker', 'IsTodayHighlighted'): True, ('CalendarDatePicker', 'IsGroupLabelVisible'): True,
            ('DatePicker', 'DayVisible'): True, ('DatePicker', 'MonthVisible'): True, ('DatePicker', 'YearVisible'): True,
            ('TimePicker', 'MinuteIncrement'): 1, ('AutoSuggestBox', 'UpdateTextOnSelect'): True,
            ('ListViewBase', 'ShowsScrollingPlaceholders'): True, ('ListViewBase', 'IsMultiSelectCheckBoxEnabled'): True, ('Frame', 'IsNavigationStackEnabled'): True,
            ('TreeView', 'CanDragItems'): True, ('TreeView', 'CanReorderItems'): True,
            ('MediaTransportControls', 'IsVolumeButtonVisible'): True,
            ('MediaTransportControls', 'IsSeekBarVisible'): True, ('MediaTransportControls', 'IsVolumeEnabled'): True,
            ('MediaTransportControls', 'IsSeekEnabled'): True,
            ('MediaTransportControls', 'IsFullWindowButtonVisible'): True, ('MediaTransportControls', 'IsFullWindowEnabled'): True,
            ('MediaTransportControls', 'IsZoomButtonVisible'): True, ('MediaTransportControls', 'IsZoomEnabled'): True,
            ('MediaTransportControls', 'IsCompact'): False, ('PersonPicture', 'PreferSmallImage'): False,
            ('ColorPicker', 'IsColorSliderVisible'): True, ('ColorPicker', 'IsColorChannelTextInputVisible'): True,
            ('ColorPicker', 'IsHexInputVisible'): True, ('ColorPicker', 'IsColorPreviewVisible'): True,
            ('ColorPicker', 'MaxHue'): 359, ('ColorPicker', 'MaxSaturation'): 100, ('ColorPicker', 'MaxValue'): 100,
            ('ColorPicker', 'MinSaturation'): 0, ('KeyboardAccelerator', 'IsEnabled'): True, ('ColorPicker', 'IsMoreButtonVisible'): False,
            ('Control', 'IsEnabled'): True, ('Control', 'IsTabStop'): True,
            ('Control', 'HorizontalContentAlignment'): 1, ('Control', 'VerticalContentAlignment'): 1}

HAND.update({('IConnectedAnimationServiceStatics', 'GetForCurrentView'): 'connected_service_get',
             ('ISelectorStatics', 'GetIsSelectionActive'): 'selector_is_selection_active',
             ('ITimelineStatics', 'get_AllowDependentAnimations'): 'timeline_get_allow_dependent',
             ('ITimelineStatics', 'put_AllowDependentAnimations'): 'timeline_put_allow_dependent'})
# interfaces generated for every class that has them even though some classes implement them by hand: the generated
# tear-off is only asked for by an object whose own code doesn't answer it (ListView, TextBox... for IControl)
ALWAYS = {'Windows.UI.Xaml.Controls.IControl'}

XAML_MARKER = '/* classes whose static interfaces (dependency properties) statics_gen.c provides */'

C_PRIM = {'boolean': 'boolean', 'WCHAR': 'WCHAR', 'INT8': 'INT8', 'BYTE': 'BYTE', 'INT16': 'INT16', 'UINT16': 'UINT16',
          'INT32': 'INT32', 'UINT32': 'UINT32', 'INT64': 'INT64', 'UINT64': 'UINT64', 'FLOAT': 'FLOAT', 'DOUBLE': 'DOUBLE',
          'HSTRING': 'HSTRING', 'GUID': 'GUID', 'HRESULT': 'HRESULT', 'IInspectable': 'IInspectable *'}
# value types an attached accessor can box and unbox (the PropertyValue kinds), by C type
BOXABLE = {'boolean': 'Boolean', 'INT32': 'Int32', 'UINT32': 'UInt32', 'INT64': 'Int64', 'UINT64': 'UInt64',
           'DOUBLE': 'Double', 'FLOAT': 'Single', 'HSTRING': 'String', 'gen_TimeSpan': 'TimeSpan', 'gen_DateTime': 'DateTime',
           'gen_Point': 'Point', 'gen_Size': 'Size', 'gen_Rect': 'Rect', 'WCHAR': 'Char16', 'BYTE': 'UInt8',
           'INT16': 'Int16', 'UINT16': 'UInt16'}


class Gen:
    def __init__(self, winmd, tree):
        self.w = WinRT(Metadata(winmd))
        known = cov.known_interfaces(winmd)
        own = os.path.join(tree, 'dlls', 'windows.ui.xaml', 'statics_gen.c')   # left out: it is what is being made
        if os.path.exists(own): os.rename(own, own + '.old')
        try: self.have_vtable = set(cov.scan(tree, known))   # interfaces with a vtable somewhere (even all stubs)
        finally:
            if os.path.exists(own + '.old'): os.rename(own + '.old', own)
        self.registered = set()
        for root, _, files in os.walk(os.path.join(tree, 'dlls')):
            if 'classes.idl' in files:
                text = open(os.path.join(root, 'classes.idl')).read()
                ns_stack = []
                for m in re.finditer(r'namespace\s+([\w.]+)\s*\{|runtimeclass\s+(\w+)\s*;|\}', text):
                    if m.group(1): ns_stack.append(m.group(1))
                    elif m.group(2) and ns_stack: self.registered.add(ns_stack[-1] + '.' + m.group(2))
                    elif m.group(0) == '}' and ns_stack: ns_stack.pop()
        # the classes this script registered itself (its section of windows.ui.xaml's classes.idl) are still its own
        idl = os.path.join(tree, 'dlls', 'windows.ui.xaml', 'classes.idl')
        text = open(idl).read() if os.path.exists(idl) else ''
        if XAML_MARKER in text:
            ns = None
            for m in re.finditer(r'namespace\s+([\w.]+)\s*\{|runtimeclass\s+(\w+)\s*[;\n]', text[text.index(XAML_MARKER):]):
                if m.group(1): ns = m.group(1)
                else: self.registered.discard(ns + '.' + m.group(2))
        self.structs = collections.OrderedDict()   # full name -> C name
        self.guids = collections.OrderedDict()     # C name -> guid string
        self.vector_tables = collections.OrderedDict()   # C name -> the struct vector_iids of a collection property
        self.markup_props = {}                     # (owner short, property) -> (kind, enum full name or None)
        self.short_used = collections.Counter()

    # ---- types
    def kind_of(self, name):
        return self.w.kind(self.w.types[name]) if name in self.w.types else None

    def struct_c(self, name):
        if name == 'Windows.Foundation.TimeSpan': c = 'gen_TimeSpan'
        else: c = 'gen_' + name.rsplit('.', 1)[1]
        if name not in self.structs:
            idx = self.w.types[name]
            for _, _, t, _ in self.w.fields(idx):
                if t.kind == 'named' and self.kind_of(t.name) == 'struct': self.struct_c(t.name)
            self.structs[name] = c
        return c

    def ctype(self, t):
        if t.kind == 'prim': return C_PRIM[t.name]
        if t.kind == 'generic': return 'IInspectable *'
        if t.kind == 'named':
            k = self.kind_of(t.name)
            if k == 'enum': return 'INT32' if not self.enum_unsigned(t.name) else 'UINT32'
            if t.name == 'Windows.Foundation.EventRegistrationToken': return 'EventRegistrationToken'
            if k == 'struct': return self.struct_c(t.name)
            if t.name == 'Windows.UI.Xaml.Interop.TypeName': return 'gen_TypeName'
            return 'IInspectable *'
        raise ValueError(t.kind)

    def enum_unsigned(self, name):
        idx = self.w.types[name]
        for flags, fname, t, _ in self.w.fields(idx):
            if fname == 'value__': return t.kind == 'prim' and t.name == 'UINT32'
        return False

    def iface_iid(self, t):
        """C name of the IID to QueryInterface a value of type t to, or None for IInspectable."""
        if t.kind == 'prim' and t.name == 'IInspectable': return None
        if t.kind != 'named' or t.name not in self.w.types: return None
        idx = self.w.types[t.name]
        k = self.w.kind(idx)
        if k == 'runtimeclass':
            for iface, ii in self.w.ifaces[idx]:
                if self.w.attr(ii, 'DefaultAttribute'):
                    d = self.w.typespec(iface)
                    if d.kind != 'named': return None
                    return self.iface_iid(d)
            return None
        if k != 'interface': return None
        g = self.w.guid(idx)
        if not g: return None
        c = 'gen_IID_' + t.name.replace('.', '_')
        self.guids[c] = g
        return c

    # ---- one interface
    def params(self, m):
        """C parameter list (after the interface pointer) and argument kinds, or None if it can't be expressed."""
        ps = []
        for pn, t, pf in m['args']:
            pn = 'p_' + pn
            if t.kind == 'array':
                ps.append('UINT32 %s_size' % pn)
                ps.append('void *%s' % pn)
            elif t.kind == 'byref' and t.inner.kind == 'array':
                ps.append('UINT32 *%s_size' % pn)
                ps.append('void **%s' % pn)
            elif t.kind == 'byref':
                ps.append('%s *%s' % (self.ctype(t.inner), pn))
            else:
                ps.append('%s %s' % (self.ctype(t), pn))
        r = m['ret']
        if r.kind == 'array':
            ps.append('UINT32 *result_size')
            ps.append('void **result')
        elif not (r.kind == 'prim' and r.name == 'void'):
            ps.append('%s *result' % self.ctype(r))
        return ps

    def method(self, cls_short, iface_short, m, names):
        name = m['name']
        if 'OverloadAttribute' in m['attrs']: name = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
        fn = 'gen_%s_%s' % (iface_short, name)
        ps = self.params(m)
        sig = 'static HRESULT WINAPI %s( void *iface%s )' % (fn, ''.join(', ' + p for p in ps))
        r = m['ret']
        args = m['args']
        dp_type = r.kind == 'named' and r.name == 'Windows.UI.Xaml.DependencyProperty'
        mm = re.match(r'^get_(\w+)Property$', m['name'])
        if mm and not args and dp_type:
            return fn, True, 'GEN_DP( %s, %s, %s )\n' % (fn, cls_short, mm.group(1))
        mm = re.match(r'^get_(\w+)Event$', m['name'])
        if mm and not args and r.kind == 'named' and r.name == 'Windows.UI.Xaml.RoutedEvent':
            return fn, True, 'GEN_ROUTED_EVENT( %s, %s, %s )\n' % (fn, cls_short, mm.group(1))
        mm = re.match(r'^Get(\w+)$', m['name'])
        if mm and len(args) == 1 and args[0][1].kind in ('named',) and self.kind_of(args[0][1].name) in ('runtimeclass', 'interface') \
                and not (r.kind == 'prim' and r.name == 'void') and r.kind != 'array' and ('get_%sProperty' % mm.group(1)) in names:
            code = self.get_code('GEN_A', fn, r, cls_short, mm.group(1))
            if code: return fn, True, code
        mm = re.match(r'^Set(\w+)$', m['name'])
        if mm and len(args) == 2 and args[0][1].kind == 'named' and self.kind_of(args[0][1].name) in ('runtimeclass', 'interface') \
                and r.kind == 'prim' and r.name == 'void' and args[1][1].kind != 'array' and ('get_%sProperty' % mm.group(1)) in names:
            code = self.set_code('GEN_A', fn, args[1][1], cls_short, mm.group(1))
            if code: return fn, True, code
        # XamlBindingHelper (compiled x:Bind code): SetPropertyFrom<Type>( dependencyObject, propertyToSet, value )
        mm = re.match(r'^SetPropertyFrom(\w+)$', m['name'])
        if mm and iface_short == 'IXamlBindingHelperStatics' and len(args) == 3:
            names = [p.split()[-1].lstrip('*') for p in ps]
            ct = self.ctype(args[2][1])
            if mm.group(1) == 'String':
                body = '    return xaml_binding_set_string( %s, %s, %s );\n' % tuple(names)
            elif ct.strip() == 'IInspectable *':
                body = '    return xaml_binding_set( %s, %s, %s );\n' % tuple(names)
            elif BOXABLE.get(ct):
                body = ('    IInspectable *value = NULL;\n    HRESULT hr = gen_box_%s( %s, &value );\n'
                        '    if (SUCCEEDED(hr)) hr = xaml_binding_set( %s, %s, value );\n'
                        '    if (value) IInspectable_Release( value );\n    return hr;\n') % (
                            BOXABLE[ct], names[2], names[0], names[1])
            else: body = None
            if body: return fn, True, '%s\n{\n%s}\n' % (sig, body)
        if iface_short == 'IXamlBindingHelperStatics' and m['name'] == 'ConvertValue':
            names = [p.split()[-1].lstrip('*') for p in ps]
            return fn, True, '%s\n{\n    return xaml_binding_convert( %s.Name, %s, result );\n}\n' % (sig, names[0], names[1])
        if (iface_short, name) in CODE:
            names = [p.split()[-1].lstrip('*') for p in ps]
            result = names[-1] if names and names[-1] == 'result' else 'result'
            return fn, True, '%s\n{\n    %s\n}\n' % (sig, CODE[(iface_short, name)].format(*names, result=result))
        if (iface_short, name) in HAND:
            return fn, True, '%s\n{\n    return %s( %s );\n}\n' % (
                sig, HAND[(iface_short, name)], ', '.join(p.split()[-1].lstrip('*') for p in ps))
        return fn, False, '%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig

    def run(self):
        classes = []   # (class full name, [(iface full, short, [fn])])
        bodies = []
        for full, idx in sorted(self.w.types.items()):
            if not full.startswith('Windows.UI.Xaml.') or self.w.kind(idx) != 'runtimeclass': continue
            statics = []
            for v in self.w.attr((0x02, idx + 1), 'StaticAttribute'):
                s, _ = attr_string(v, 2)
                if s and s in self.w.types and self.w.kind(self.w.types[s]) == 'interface': statics.append(s)
            entries = []
            for s in statics:
                if s in self.have_vtable or '`' in s: continue
                ms = self.w.methods(self.w.types[s])
                if not ms: continue
                names = {m['name'] for m in ms}
                short = s.rsplit('.', 1)[1]
                self.short_used[short] += 1
                cname = short if self.short_used[short] == 1 else '%s_%d' % (short, self.short_used[short])
                fns, real = [], 0
                for m in ms:
                    fn, ok, body = self.method(full.rsplit('.', 1)[1], cname, m, names)
                    fns.append(fn)
                    bodies.append(body)
                    real += ok
                if not real: continue
                self.guids['IID_' + cname] = self.w.guid(self.w.types[s])
                entries.append((s, cname, fns))
            if entries: classes.append((full, entries))
        return classes, bodies

    # ---- parameterized IIDs, as widl and Windows compute them
    def signature(self, t):
        P = {'boolean': 'b1', 'WCHAR': 'c2', 'INT8': 'i1', 'BYTE': 'u1', 'INT16': 'i2', 'UINT16': 'u2', 'INT32': 'i4',
             'UINT32': 'u4', 'INT64': 'i8', 'UINT64': 'u8', 'FLOAT': 'f4', 'DOUBLE': 'f8', 'HSTRING': 'string',
             'GUID': 'g16', 'IInspectable': 'cinterface(IInspectable)'}
        if t.kind == 'prim':
            if t.name not in P: raise KeyError(t.name)
            return P[t.name]
        if t.kind == 'generic':
            idx = self.w.types[t.name]
            return 'pinterface({%s};%s)' % (self.w.guid(idx), ';'.join(self.signature(a) for a in t.args))
        if t.kind != 'named' or t.name not in self.w.types: raise KeyError(t.name)
        idx = self.w.types[t.name]
        k = self.w.kind(idx)
        if k == 'enum': return 'enum(%s;%s)' % (t.name, 'u4' if self.enum_unsigned(t.name) else 'i4')
        if k == 'struct':
            return 'struct(%s;%s)' % (t.name, ';'.join(self.signature(ft) for flags, _, ft, _ in self.w.fields(idx)
                                                       if not flags & 0x10))
        if k == 'interface': return '{%s}' % self.w.guid(idx)
        if k == 'delegate': return 'delegate({%s})' % self.w.guid(idx)
        if k == 'runtimeclass':
            for iface, ii in self.w.ifaces[idx]:
                if self.w.attr(ii, 'DefaultAttribute'):
                    return 'rc(%s;%s)' % (t.name, self.signature(self.w.typespec(iface)))
        raise KeyError(t.name)

    def piid(self, t):
        import uuid
        return str(uuid.uuid5(uuid.UUID('11f47ad5-7b73-42c0-abae-878b1e16adee'), self.signature(t)))

    def value_iid(self, t):
        """C name of the IID a reference value of type t is QueryInterface'd to (None: IInspectable itself)."""
        if t.kind == 'generic':
            try: g = self.piid(t)
            except KeyError: return False
            c = 'gen_PIID_%s' % g.replace('-', '_')
            self.guids[c] = g
            return c
        return self.iface_iid(t)

    def reference_iid(self, t):
        """C name of the IID of IReference<t> for a struct t."""
        import uuid
        sig = 'pinterface({61c17706-2d65-11e0-9ae8-d48564015472};%s)' % self.signature(t)
        g = str(uuid.uuid5(uuid.UUID('11f47ad5-7b73-42c0-abae-878b1e16adee'), sig))
        c = 'gen_PIID_%s' % g.replace('-', '_')
        self.guids[c] = g
        return c

    # ---- instance interfaces: tear-offs on the objects of a class and the classes deriving from it
    def member(self, cls_short, iface_short, m):
        name = m['name']
        if 'OverloadAttribute' in m['attrs']: name = attr_string(m['attrs']['OverloadAttribute'], 2)[0]
        fn = 'gen_%s_%s' % (iface_short, name)
        sig = 'static HRESULT WINAPI %s( void *iface%s )' % (fn, ''.join(', ' + p for p in self.params(m)))
        r, args, special = m['ret'], m['args'], bool(m['flags'] & 0x0800)
        stub = (fn, False, '%s\n{\n    FIXME( "iface %%p stub!\\n", iface );\n    return E_NOTIMPL;\n}\n' % sig)
        if (iface_short, name) in CODE:
            names = [p.split()[-1].lstrip('*') for p in self.params(m)]
            result = names[-1] if names and names[-1] == 'result' else 'result'
            code = CODE[(iface_short, name)]
            result_iid = self.value_iid(r) if '{result_iid}' in code else None
            return fn, True, '%s\n{\n    %s\n}\n' % (sig, code.format(*names, result=result, result_iid=result_iid))
        if (iface_short, name) in MEMBER_HAND:
            return fn, True, '%s\n{\n    return %s( %s );\n}\n' % (sig, MEMBER_HAND[(iface_short, name)], ', '.join(
                ['GEN_TARGET'] + [p.split()[-1].lstrip('*') for p in self.params(m)]))
        if not special: return stub
        mm = re.match(r'^(get|put|add|remove)_(\w+)$', m['name'])
        if not mm: return stub
        op, prop = mm.groups()
        if op == 'add' and len(args) == 1 and r.kind == 'named':
            return fn, True, 'GEN_M_ADD( %s, %s )\n' % (fn, prop)
        if op == 'remove' and len(args) == 1 and r.kind == 'prim' and r.name == 'void':
            return fn, True, 'GEN_M_REMOVE( %s, %s )\n' % (fn, prop)
        if op == 'get' and not args and not (r.kind == 'prim' and r.name == 'void') and r.kind != 'array':
            code = self.get_code('GEN_M', fn, r, cls_short, prop)
            return (fn, True, code) if code else stub
        if op == 'put' and len(args) == 1 and r.kind == 'prim' and r.name == 'void' and args[0][1].kind != 'array':
            code = self.set_code('GEN_M', fn, args[0][1], cls_short, prop)
            return (fn, True, code) if code else stub
        return stub

    COLLECTION_TEMPLATES = {'vector': '913337e9-11a1-4345-a3a2-4e7f956e222d', 'view': 'bbe1fa4c-b0e3-4583-baef-1f1b2e483e56',
                            'iterable': 'faa585ea-6214-4217-afda-7f46de5869b3', 'iterator': '6a79e863-4300-459a-9966-cbb660963ee1'}

    def vector_iids(self, t):
        """the C name of a static struct vector_iids for IVector<T> of an object type T, or None"""
        import uuid
        if t.kind != 'generic' or t.name != 'Windows.Foundation.Collections.IVector`1': return None
        arg = t.args[0]
        if self.ctype(arg) != 'IInspectable *' or arg.kind == 'generic': return None
        try: arg_sig = self.signature(arg)
        except KeyError: return None
        names = {}
        for k, g in self.COLLECTION_TEMPLATES.items():
            piid = str(uuid.uuid5(uuid.UUID('11f47ad5-7b73-42c0-abae-878b1e16adee'), 'pinterface({%s};%s)' % (g, arg_sig)))
            names[k] = 'gen_PIID_%s' % piid.replace('-', '_')
            self.guids[names[k]] = piid
        element = self.value_iid(arg) or 'IID_IInspectable'
        if element is False: return None
        c = 'gen_vector_iids_%s' % names['vector'][9:]
        self.vector_tables[c] = '{ &%s, &%s, &%s, &%s, &%s }' % (names['vector'], names['view'], names['iterable'],
                                                                 names['iterator'], element)
        return c

    def get_code(self, pfx, fn, t, owner, prop):
        ct = self.ctype(t)
        if ct == 'IInspectable *' and pfx == 'GEN_M':
            iids = self.vector_iids(t)
            if iids: return 'GEN_M_GET_VECTOR( %s, %s, %s, %s )\n' % (fn, owner, prop, iids)
        if ct == 'IInspectable *':
            iid = self.value_iid(t)
            if iid is False: return None
            return '%s_GET_OBJ( %s, %s, %s, %s )\n' % (pfx, fn, owner, prop, '&' + iid if iid else 'NULL')
        kind = BOXABLE.get(ct) or {'INT32': 'Int32', 'UINT32': 'UInt32'}.get(ct)
        default = DEFAULTS.get((owner, prop)) if pfx == 'GEN_M' else None
        if kind and default is not None:
            want = {bool: 'Boolean', int: 'Int32', float: 'Double'}[type(default)]
            if kind != want: sys.exit('DEFAULTS: %s.%s is a %s, not a %s' % (owner, prop, kind, want))
            lit = ('TRUE' if default else 'FALSE') if isinstance(default, bool) else repr(default)
            return 'GEN_M_GET_DEFAULT( %s, %s, %s, %s, %s, %s )\n' % (fn, owner, prop, ct, kind, lit)
        if kind: return '%s_GET( %s, %s, %s, %s, %s )\n' % (pfx, fn, owner, prop, ct, kind)
        if t.kind == 'named' and self.kind_of(t.name) == 'struct':
            try: iid = self.reference_iid(t)
            except KeyError: return None
            return '%s_GET_STRUCT( %s, %s, %s, %s, %s )\n' % (pfx, fn, owner, prop, ct, iid)
        return None

    def set_code(self, pfx, fn, t, owner, prop):
        ct = self.ctype(t)
        if ct == 'IInspectable *':
            if pfx == 'GEN_M':
                plain = t.kind == 'prim' and t.name == 'IInspectable'
                self.markup_props[(owner, prop)] = ('Object' if plain else 'Typed', None)
            return '%s_PUT_OBJ( %s, %s, %s )\n' % (pfx, fn, owner, prop)
        kind = BOXABLE.get(ct) or {'INT32': 'Int32', 'UINT32': 'UInt32'}.get(ct)
        if kind and pfx == 'GEN_M' and kind in ('Boolean', 'Int32', 'UInt32', 'Int64', 'Double', 'Single', 'String'):
            enum = t.name if t.kind == 'named' and self.kind_of(t.name) == 'enum' else None
            self.markup_props[(owner, prop)] = (kind, enum)
        if kind: return '%s_PUT( %s, %s, %s, %s, %s )\n' % (pfx, fn, owner, prop, ct, kind)
        if t.kind == 'named' and self.kind_of(t.name) == 'struct':
            try: iid = self.reference_iid(t)
            except KeyError: return None
            return '%s_PUT_STRUCT( %s, %s, %s, %s, %s )\n' % (pfx, fn, owner, prop, ct, iid)
        return None

    def markup_table(self):
        """the generated properties markup can set: their type, and an enum's literals as "Name=value;..." """
        consts = {}
        for typ, parent, value in self.w.md.tables.get(0x0B, []):
            if parent[0] == 0x04: consts[parent[1]] = struct.unpack('<i' if (typ & 0xff) == 0x08 else '<I', value[:4])[0]
        enums = {}
        for kind, enum in self.markup_props.values():
            if not enum or enum in enums: continue
            lits = ['%s=%d' % (fname, consts.get(f, 0)) for flags, fname, _, f in self.w.fields(self.w.types[enum])
                    if flags & 0x10]
            enums[enum] = ';'.join(lits)
        rows = []
        for (owner, prop), (kind, enum) in sorted(self.markup_props.items()):
            rows.append('    { L"%s", L"%s", GEN_MARKUP_%s, %s },' % (owner, prop, kind.upper(),
                                                                 'L"%s"' % enums[enum] if enum else 'NULL'))
        all_enums = []
        for full, idx in sorted(self.w.types.items()):
            if not full.startswith('Windows.UI.Xaml.') or self.w.kind(idx) != 'enum': continue
            lits = ['%s=%d' % (fname, consts.get(f, 0)) for flags, fname, _, f in self.w.fields(idx) if flags & 0x10]
            all_enums.append('    { L"%s", L"%s" },' % (full, ';'.join(lits)))
        return ('\n/* the properties markup sets through the generated interfaces (by owner, then name) */\n'
                'static const struct gen_markup_prop gen_markup_props[] =\n{\n%s\n};\n' % '\n'.join(rows) +
                '\n/* every Windows.UI.Xaml enum, sorted by name: its literals as "Name=value;..." */\n'
                'static const struct { const WCHAR *type, *literals; } gen_enums[] =\n{\n%s\n};\n' % '\n'.join(all_enums))

    def members(self):
        """(class full name, parent full name or None, [(iface full, C name, [fn])]) for every Windows.UI.Xaml class."""
        classes, bodies = [], []
        for full, idx in sorted(self.w.types.items()):
            if not full.startswith('Windows.UI.Xaml.') or self.w.kind(idx) != 'runtimeclass': continue
            ext = self.w.md.tables[0x02][idx][3]
            parent = self.w.typename_of(ext) if ext[1] else None
            if parent and not parent.startswith('Windows.UI.Xaml.'): parent = None
            entries = []
            for iface, _ in self.w.ifaces[idx]:
                t = self.w.typespec(iface)
                if t.kind != 'named' or (t.name in self.have_vtable and t.name not in ALWAYS) or t.name not in self.w.types:
                    continue
                s = t.name
                if s.endswith('Overrides') or '`' in s: continue
                ex = self.w.attr((0x02, self.w.types[s] + 1), 'ExclusiveToAttribute')
                if not ex or attr_string(ex[0], 2)[0] != full: continue
                ms = self.w.methods(self.w.types[s])
                short = s.rsplit('.', 1)[1]
                self.short_used[short] += 1
                cname = short if self.short_used[short] == 1 else '%s_%d' % (short, self.short_used[short])
                fns, real, bs = [], 0 if ms else 1, []   # a marker interface (IMenuFlyoutItemBase) is answered too
                for m in ms:
                    fn, ok, body = self.member(full.rsplit('.', 1)[1], cname, m)
                    fns.append(fn)
                    bs.append(body)
                    real += ok
                if not real: continue
                bodies.extend(bs)
                self.guids['IID_' + cname] = self.w.guid(self.w.types[s])
                entries.append((s, cname, fns))
            classes.append((full, parent, entries))
        return classes, bodies

    def struct_defs(self):
        out = []
        for name, c in self.structs.items():
            if c in ('gen_TimeSpan',): continue
            fields = [(fn, self.ctype(t)) for flags, fn, t, _ in self.w.fields(self.w.types[name]) if not flags & 0x10]
            out.append('typedef struct %s\n{\n%s} %s;\n' % (c, ''.join('    %s %s;\n' % (t, f) for f, t in fields), c))
        return '\n'.join(out)


def classes_idl_section(names, include_dir):
    """classes.idl lines registering the classes: widl registers a runtime class only when it is defined with an
    activatable, static or composable attribute, so a class Wine's IDL doesn't define gets a minimal definition."""
    import collections
    from winmd2idl import idl_definitions
    defined = idl_definitions(include_dir)
    by = collections.OrderedDict()
    for c in names:
        ns, _, n = c.rpartition('.')
        by.setdefault(ns, []).append((n, c in defined))
    imports = sorted({defined[c] for c in names if c in defined})
    out = ''.join('import "%s";\n' % f for f in imports)
    for ns, classes in by.items():
        out += '\nnamespace %s {\n' % ns
        for n, ok in classes:
            if ok: out += '    runtimeclass %s;\n' % n
            else:
                out += ('    [activatable(Windows.Foundation.UniversalApiContract, 1.0), '
                        'contract(Windows.Foundation.UniversalApiContract, 1.0)]\n'
                        '    runtimeclass %s\n    {\n        [default] interface IInspectable;\n    }\n' % n)
        out += '}\n'
    return out


def guid_c(name, g):
    a = g.split('-')
    b = a[3] + a[4]
    return 'static const GUID %s = {0x%s,0x%s,0x%s,{%s}};' % (
        name, a[0], a[1], a[2], ','.join('0x' + b[i:i + 2] for i in range(0, 16, 2)))


HEADER = r'''/* Generated by scripts/xaml-statics-gen.py from Windows metadata: do not edit, run the script again.
 *
 * The static interfaces of Windows.UI.Xaml classes that hold their dependency properties: get_<Name>Property is the
 * built-in property <Class>.<Name>, the one DependencyObject.GetValue/SetValue and the markup engine use, and an
 * attached property's Get<Name>/Set<Name> read and write its value on the target, boxed as a PropertyValue.
 *
 * This library is free software; you can redistribute it and/or
 * modify it under the terms of the GNU Lesser General Public
 * License as published by the Free Software Foundation; either
 * version 2.1 of the License, or (at your option) any later version.
 *
 * This library is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GNU
 * Lesser General Public License for more details.
 *
 * You should have received a copy of the GNU Lesser General Public
 * License along with this library; if not, write to the Free Software
 * Foundation, Inc., 51 Franklin St, Fifth Floor, Boston, MA 02110-1301, USA
 */

#include <math.h>

#include "private.h"
#include "wine/list.h"

WINE_DEFAULT_DEBUG_CHANNEL(xaml);

typedef struct { INT64 Duration; } gen_TimeSpan;
'''

RUNTIME = r'''
/* a property markup can set (gen_markup_props) */
enum gen_markup_kind
{
    GEN_MARKUP_OBJECT, GEN_MARKUP_TYPED, GEN_MARKUP_BOOLEAN, GEN_MARKUP_INT32, GEN_MARKUP_UINT32, GEN_MARKUP_INT64,
    GEN_MARKUP_DOUBLE, GEN_MARKUP_SINGLE, GEN_MARKUP_STRING,
};

struct gen_markup_prop
{
    const WCHAR *owner;
    const WCHAR *name;
    enum gen_markup_kind kind;
    const WCHAR *literals;   /* an enum's: "Name=value;..." */
};
/* ---- the values ---- */

static HRESULT gen_dp( const WCHAR *owner, const WCHAR *name, void **result )
{
    IDependencyProperty *dp;

    if (!result) return E_POINTER;
    if (!(dp = dp_builtin( owner, name ))) return E_OUTOFMEMORY;
    IDependencyProperty_AddRef( dp );
    *result = dp;
    return S_OK;
}

static IDependencyObject *gen_key( IInspectable *target )
{
    IDependencyObject *key;
    if (!target || FAILED(IInspectable_QueryInterface( target, &IID_IDependencyObject, (void **)&key ))) return NULL;
    return key;
}

static WCHAR *gen_attached_owner( const WCHAR *owner, WCHAR *buf, SIZE_T len )
{
    swprintf( buf, len, L"wine.generated.%s", owner );
    return buf;
}

/* the markup engine's value of the attached property or, for one it doesn't keep, what the app set */
static HRESULT gen_get( IInspectable *target, const WCHAR *owner, const WCHAR *name, IInspectable **value )
{
    IDependencyObject *key;
    IDependencyProperty *dp;
    WCHAR buf[128];
    HRESULT hr;

    *value = NULL;
    if (markup_bag_get( target, name, value )) return S_OK;   /* a storyboard's or an animation's */
    if (!(key = gen_key( target ))) return E_INVALIDARG;
    if (!(dp = dp_builtin( owner, name ))) hr = E_OUTOFMEMORY;
    else hr = dp_get_value( key, dp, value );
    if (SUCCEEDED(hr) && !*value && (dp = dp_attached( gen_attached_owner( owner, buf, ARRAY_SIZE(buf) ), name, NULL )))
        hr = dp_get_value( key, dp, value );
    IDependencyObject_Release( key );
    return hr;
}

static HRESULT gen_set( IInspectable *target, const WCHAR *owner, const WCHAR *name, IInspectable *value )
{
    IDependencyObject *key;
    IDependencyProperty *dp;
    WCHAR buf[128];
    HRESULT hr = E_OUTOFMEMORY;

    if (markup_bag_set( target, name, value )) return S_OK;
    if (!(key = gen_key( target ))) return E_INVALIDARG;
    if ((dp = dp_builtin( owner, name ))) hr = dp_set_value( key, dp, value );
    if (SUCCEEDED(hr) && (dp = dp_attached( gen_attached_owner( owner, buf, ARRAY_SIZE(buf) ), name, NULL )))
        hr = dp_set_value( key, dp, value );
    IDependencyObject_Release( key );
    return hr;
}

static IPropertyValueStatics *gen_property_values(void)
{
    static IPropertyValueStatics *statics;
    IPropertyValueStatics *value;
    HSTRING name;

    if (statics) return statics;
    if (FAILED(WindowsCreateString( L"Windows.Foundation.PropertyValue", 32, &name ))) return NULL;
    if (SUCCEEDED(RoGetActivationFactory( name, &IID_IPropertyValueStatics, (void **)&value )) &&
        InterlockedCompareExchangePointer( (void **)&statics, value, NULL ))
        IPropertyValueStatics_Release( value );
    WindowsDeleteString( name );
    return statics;
}

#define GEN_BOX( kind, type ) \
    static inline HRESULT gen_box_##kind( type value, IInspectable **out ) \
    { \
        IPropertyValueStatics *statics = gen_property_values(); \
        if (!statics) return E_FAIL; \
        return IPropertyValueStatics_Create##kind( statics, value, out ); \
    } \
    static inline HRESULT gen_unbox_##kind( IInspectable *object, type *value ) \
    { \
        IPropertyValue *property; \
        HRESULT hr; \
        if (FAILED(IInspectable_QueryInterface( object, &IID_IPropertyValue, (void **)&property ))) return S_OK; \
        if (FAILED(hr = IPropertyValue_Get##kind( property, value ))) WARN( "not a " #kind ": %#lx\n", hr ); \
        IPropertyValue_Release( property ); \
        return S_OK; \
    }

#define GEN_BOX_STRUCT( kind, type, real ) \
    static inline HRESULT gen_box_##kind( type value, IInspectable **out ) \
    { \
        IPropertyValueStatics *statics = gen_property_values(); \
        if (!statics) return E_FAIL; \
        return IPropertyValueStatics_Create##kind( statics, *(real *)&value, out ); \
    } \
    static inline HRESULT gen_unbox_##kind( IInspectable *object, type *value ) \
    { \
        IPropertyValue *property; \
        HRESULT hr; \
        if (FAILED(IInspectable_QueryInterface( object, &IID_IPropertyValue, (void **)&property ))) return S_OK; \
        if (FAILED(hr = IPropertyValue_Get##kind( property, (real *)value ))) WARN( "not a " #kind ": %#lx\n", hr ); \
        IPropertyValue_Release( property ); \
        return S_OK; \
    }

/* a struct value other than the PropertyValue kinds: an IReference<T> */
struct gen_reference
{
    IInspectable IInspectable_iface;   /* IReference<T>: get_Value copies the value */
    LONG ref;
    GUID iid;
    SIZE_T size;
    BYTE data[1];
};

static HRESULT WINAPI gen_reference_QueryInterface( IInspectable *iface, REFIID iid, void **out )
{
    struct gen_reference *impl = CONTAINING_RECORD( iface, struct gen_reference, IInspectable_iface );

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) ||
        IsEqualGUID( iid, &IID_IAgileObject ) || IsEqualGUID( iid, &impl->iid ))
    {
        IInspectable_AddRef( (*out = iface) );
        return S_OK;
    }
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG WINAPI gen_reference_AddRef( IInspectable *iface )
{
    return InterlockedIncrement( &CONTAINING_RECORD( iface, struct gen_reference, IInspectable_iface )->ref );
}

static ULONG WINAPI gen_reference_Release( IInspectable *iface )
{
    struct gen_reference *impl = CONTAINING_RECORD( iface, struct gen_reference, IInspectable_iface );
    ULONG ref = InterlockedDecrement( &impl->ref );
    if (!ref) free( impl );
    return ref;
}

static HRESULT WINAPI gen_reference_GetIids( IInspectable *iface, ULONG *count, IID **iids ) { return E_NOTIMPL; }

static HRESULT WINAPI gen_reference_GetRuntimeClassName( IInspectable *iface, HSTRING *name )
{
    return WindowsCreateString( L"Windows.Foundation.IReference`1", 31, name );
}

static HRESULT WINAPI gen_reference_GetTrustLevel( IInspectable *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

static HRESULT WINAPI gen_reference_get_Value( IInspectable *iface, void *value )
{
    struct gen_reference *impl = CONTAINING_RECORD( iface, struct gen_reference, IInspectable_iface );
    if (!value) return E_POINTER;
    memcpy( value, impl->data, impl->size );
    return S_OK;
}

static const void *gen_reference_vtbl[] =
{
    gen_reference_QueryInterface, gen_reference_AddRef, gen_reference_Release, gen_reference_GetIids,
    gen_reference_GetRuntimeClassName, gen_reference_GetTrustLevel, gen_reference_get_Value,
};

static HRESULT gen_box_struct( const GUID *iid, const void *data, SIZE_T size, IInspectable **out )
{
    struct gen_reference *impl;

    if (!(impl = calloc( 1, sizeof(*impl) + size ))) return E_OUTOFMEMORY;
    impl->IInspectable_iface.lpVtbl = (void *)gen_reference_vtbl;
    impl->ref = 1;
    impl->iid = *iid;
    impl->size = size;
    memcpy( impl->data, data, size );
    *out = &impl->IInspectable_iface;
    return S_OK;
}

static HRESULT gen_unbox_struct( IInspectable *object, const GUID *iid, void *data, SIZE_T size )
{
    typedef HRESULT (WINAPI *get_value_fn)( IInspectable *iface, void *value );
    IInspectable *reference;
    HRESULT hr;

    if (FAILED(IInspectable_QueryInterface( object, iid, (void **)&reference ))) return S_OK;
    /* get_Value is IReference<T>'s first method, after IInspectable's six */
    hr = ((get_value_fn *)*(void ***)reference)[6]( reference, data );
    IInspectable_Release( reference );
    if (FAILED(hr)) memset( data, 0, size );
    return S_OK;
}

/* the handlers apps add to the events of a generated interface, by object and event: they are kept until the object
 * goes away (dp_store_free), and raised by nothing yet */
struct gen_event
{
    struct list entry;
    IDependencyObject *key;
    WCHAR name[64];
    struct event_list handlers;
};

static struct list gen_events = LIST_INIT( gen_events );
static CRITICAL_SECTION gen_events_cs;
static CRITICAL_SECTION_DEBUG gen_events_cs_debug =
{
    0, 0, &gen_events_cs,
    { &gen_events_cs_debug.ProcessLocksList, &gen_events_cs_debug.ProcessLocksList },
      0, 0, { (DWORD_PTR)(__FILE__ ": gen_events_cs") }
};
static CRITICAL_SECTION gen_events_cs = { &gen_events_cs_debug, -1, 0, 0, 0, 0 };

static struct gen_event *gen_event_find( IDependencyObject *key, const WCHAR *name, BOOL create )
{
    struct gen_event *event;

    LIST_FOR_EACH_ENTRY( event, &gen_events, struct gen_event, entry )
        if (event->key == key && !wcscmp( event->name, name )) return event;
    if (!create || !(event = calloc( 1, sizeof(*event) ))) return NULL;
    event->key = key;
    lstrcpynW( event->name, name, ARRAY_SIZE(event->name) );
    list_add_tail( &gen_events, &event->entry );
    return event;
}

static HRESULT gen_event_add( IInspectable *target, const WCHAR *name, IUnknown *handler, EventRegistrationToken *token )
{
    IDependencyObject *key;
    struct gen_event *event;
    HRESULT hr = E_OUTOFMEMORY;

    if (!handler || !token) return E_INVALIDARG;
    /* an element's (DragStarting, BringIntoViewRequested): kept where the code raising it finds it */
    if (element_from_object( target )) return element_event_add( element_from_object( target ), name, handler, token );
    if (!(key = gen_key( target ))) return E_INVALIDARG;
    EnterCriticalSection( &gen_events_cs );
    if ((event = gen_event_find( key, name, TRUE ))) hr = event_list_add( &event->handlers, handler, token );
    LeaveCriticalSection( &gen_events_cs );
    IDependencyObject_Release( key );
    TRACE( "%p %s: handler %p kept, not raised.\n", target, debugstr_w(name), handler );
    return hr;
}

/* the handlers of a non-element's event (Invoked of a KeyboardAccelerator...): (sender, args); TRUE if it had any */
BOOL xaml_generated_raise( IInspectable *target, const WCHAR *name, IInspectable *sender, IInspectable *args )
{
    typedef HRESULT (WINAPI *invoke_fn)( IUnknown *handler, IInspectable *sender, IInspectable *args );
    IUnknown **handlers = NULL;
    IDependencyObject *key;
    struct gen_event *event;
    UINT32 i, count = 0;

    if (!(key = gen_key( target ))) return FALSE;
    EnterCriticalSection( &gen_events_cs );
    if ((event = gen_event_find( key, name, FALSE )) && (count = event->handlers.count) &&
        (handlers = calloc( count, sizeof(*handlers) )))
        for (i = 0; i < count; i++) if ((handlers[i] = event->handlers.handlers[i])) IUnknown_AddRef( handlers[i] );
    LeaveCriticalSection( &gen_events_cs );
    IDependencyObject_Release( key );
    if (!handlers) return FALSE;
    for (i = 0; i < count; i++)
    {
        if (!handlers[i]) continue;
        ((invoke_fn)(*(void ***)handlers[i])[3])( handlers[i], sender, args );
        IUnknown_Release( handlers[i] );
    }
    free( handlers );
    return TRUE;
}

static HRESULT gen_event_remove( IInspectable *target, const WCHAR *name, EventRegistrationToken token )
{
    IDependencyObject *key;
    struct gen_event *event;

    if (element_from_object( target )) return element_event_remove( element_from_object( target ), name, token );
    if (!(key = gen_key( target ))) return E_INVALIDARG;
    EnterCriticalSection( &gen_events_cs );
    if ((event = gen_event_find( key, name, FALSE ))) event_list_remove( &event->handlers, token );
    LeaveCriticalSection( &gen_events_cs );
    IDependencyObject_Release( key );
    return S_OK;
}

void xaml_generated_free( IDependencyObject *key )
{
    struct gen_event *event, *next;

    EnterCriticalSection( &gen_events_cs );
    LIST_FOR_EACH_ENTRY_SAFE( event, next, &gen_events, struct gen_event, entry )
    {
        if (event->key != key) continue;
        list_remove( &event->entry );
        event_list_clear( &event->handlers );
        free( event );
    }
    LeaveCriticalSection( &gen_events_cs );
}

'''

FACTORY = r'''
/* ---- the interfaces, on a wrapper of the class's activation factory ---- */

struct gen_iface
{
    void **vtbl;
    struct gen_factory *outer;
};

struct gen_factory
{
    IActivationFactory IActivationFactory_iface;
    IActivationFactory *inner;
    const struct gen_class *cls;
    struct gen_iface ifaces[GEN_MAX_IFACES];
};

static inline struct gen_factory *gen_factory_from_IActivationFactory( IActivationFactory *iface )
{
    return CONTAINING_RECORD( iface, struct gen_factory, IActivationFactory_iface );
}

static HRESULT WINAPI gen_factory_QueryInterface( IActivationFactory *iface, REFIID iid, void **out )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    UINT i;

    if (IsEqualGUID( iid, &IID_IUnknown ) || IsEqualGUID( iid, &IID_IInspectable ) ||
        IsEqualGUID( iid, &IID_IAgileObject ) || IsEqualGUID( iid, &IID_IActivationFactory ))
    {
        *out = &impl->IActivationFactory_iface;
        return S_OK;
    }
    for (i = 0; i < impl->cls->count; i++)
    {
        if (!IsEqualGUID( iid, impl->cls->ifaces[i].iid )) continue;
        *out = &impl->ifaces[i];
        return S_OK;
    }
    if (impl->inner) return IActivationFactory_QueryInterface( impl->inner, iid, out );
    *out = NULL;
    return E_NOINTERFACE;
}

static ULONG WINAPI gen_factory_AddRef( IActivationFactory *iface ) { return 2; }
static ULONG WINAPI gen_factory_Release( IActivationFactory *iface ) { return 1; }

static HRESULT WINAPI gen_factory_GetIids( IActivationFactory *iface, ULONG *count, IID **iids )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    if (impl->inner) return IActivationFactory_GetIids( impl->inner, count, iids );
    return E_NOTIMPL;
}

static HRESULT WINAPI gen_factory_GetRuntimeClassName( IActivationFactory *iface, HSTRING *name )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    return WindowsCreateString( impl->cls->name, wcslen( impl->cls->name ), name );
}

static HRESULT WINAPI gen_factory_GetTrustLevel( IActivationFactory *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

static HRESULT WINAPI gen_factory_ActivateInstance( IActivationFactory *iface, IInspectable **instance )
{
    struct gen_factory *impl = gen_factory_from_IActivationFactory( iface );
    if (impl->inner) return IActivationFactory_ActivateInstance( impl->inner, instance );
    *instance = NULL;
    return E_NOTIMPL;
}

static const IActivationFactoryVtbl gen_factory_vtbl =
{
    gen_factory_QueryInterface, gen_factory_AddRef, gen_factory_Release, gen_factory_GetIids,
    gen_factory_GetRuntimeClassName, gen_factory_GetTrustLevel, gen_factory_ActivateInstance,
};

static HRESULT WINAPI gen_QueryInterface( void *iface, REFIID iid, void **out )
{
    struct gen_iface *impl = iface;
    return gen_factory_QueryInterface( &impl->outer->IActivationFactory_iface, iid, out );
}

static ULONG WINAPI gen_AddRef( void *iface ) { return 2; }
static ULONG WINAPI gen_Release( void *iface ) { return 1; }

static HRESULT WINAPI gen_GetIids( void *iface, ULONG *count, IID **iids )
{
    struct gen_iface *impl = iface;
    return gen_factory_GetIids( &impl->outer->IActivationFactory_iface, count, iids );
}

static HRESULT WINAPI gen_GetRuntimeClassName( void *iface, HSTRING *name )
{
    struct gen_iface *impl = iface;
    return gen_factory_GetRuntimeClassName( &impl->outer->IActivationFactory_iface, name );
}

static HRESULT WINAPI gen_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

/* a routed event (UIElement.KeyDownEvent), for UIElement.AddHandler */
#define GEN_ROUTED_EVENT( fn, owner, name ) \
    static HRESULT WINAPI fn( void *iface, void **result ) \
    { \
        TRACE( "iface %p, result %p\n", iface, result ); \
        return routed_event_get( L ## #owner, L ## #name, (IInspectable **)result ); \
    }

#define GEN_DP( fn, owner, name ) \
    static HRESULT WINAPI fn( void *iface, void **result ) \
    { \
        TRACE( "iface %p, result %p\n", iface, result ); \
        return gen_dp( L ## #owner, L ## #name, result ); \
    }

static HRESULT gen_get_object( IInspectable *target, const WCHAR *owner, const WCHAR *name, const GUID *iid, void **result )
{
    IInspectable *value;
    HRESULT hr;

    if (!result) return E_POINTER;
    *result = NULL;
    if (FAILED(hr = gen_get( target, owner, name, &value )) || !value) return hr;
    if (!iid)
    {
        *result = value;
        return S_OK;
    }
    hr = IInspectable_QueryInterface( value, iid, result );
    IInspectable_Release( value );
    return hr;
}

/* the value boxed by the call that gave hr; value is read after that call (not as its sibling argument, whose order
 * of evaluation C leaves open: 32-bit compilers read it first) */
static HRESULT gen_set_boxed( IInspectable *target, const WCHAR *owner, const WCHAR *name, HRESULT hr, IInspectable **value )
{
    if (FAILED(hr)) return hr;
    hr = gen_set( target, owner, name, *value );
    if (*value) IInspectable_Release( *value );
    return hr;
}

/* the accessors: of an attached property on a target (GEN_A_*), or of the tear-off's object (GEN_M_*) */
#define GEN_GET_BODY( target, owner, name, kind ) \
    { \
        IInspectable *value; \
        HRESULT hr; \
        if (!result) return E_POINTER; \
        memset( result, 0, sizeof(*result) ); \
        if (FAILED(hr = gen_get( target, L ## #owner, L ## #name, &value )) || !value) return hr; \
        hr = kind; \
        IInspectable_Release( value ); \
        return hr; \
    }

#define GEN_A_GET_OBJ( fn, owner, name, iid ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *target, void **result ) \
    { return gen_get_object( target, L ## #owner, L ## #name, iid, result ); }
#define GEN_A_GET( fn, owner, name, type, kind ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *target, type *result ) \
    GEN_GET_BODY( target, owner, name, gen_unbox_##kind( value, result ) )
#define GEN_A_GET_STRUCT( fn, owner, name, type, iid ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *target, type *result ) \
    GEN_GET_BODY( target, owner, name, gen_unbox_struct( value, &iid, result, sizeof(*result) ) )
#define GEN_A_PUT_OBJ( fn, owner, name ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *target, IInspectable *value ) \
    { return gen_set( target, L ## #owner, L ## #name, value ); }
#define GEN_A_PUT( fn, owner, name, type, kind ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *target, type v ) \
    { IInspectable *value = NULL; return gen_set_boxed( target, L ## #owner, L ## #name, gen_box_##kind( v, &value ), &value ); }
#define GEN_A_PUT_STRUCT( fn, owner, name, type, iid ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *target, type v ) \
    { IInspectable *value = NULL; return gen_set_boxed( target, L ## #owner, L ## #name, gen_box_struct( &iid, &v, sizeof(v), &value ), &value ); }

#define GEN_IINSPECTABLE (void *)gen_QueryInterface, (void *)gen_AddRef, (void *)gen_Release, (void *)gen_GetIids, (void *)gen_GetRuntimeClassName, (void *)gen_GetTrustLevel
'''

MEMBERS = r'''
/* ---- instance interfaces: a tear-off on the object, for its class and the classes it derives from ---- */

/* An element's generated interfaces: one per interface, kept by the element (its tear-offs list) until it goes away,
 * with the element's reference count. Apps that derive a class from a control (.NET) aggregate the element and, as
 * COM aggregation has it, release the outer object through an interface of the inner one they keep using. */
struct gen_tearoff
{
    void **vtbl;
    IInspectable *outer;   /* not referenced */
    const GUID *iid;
    struct gen_tearoff *next;
};

static HRESULT WINAPI gen_tearoff_QueryInterface( void *iface, REFIID iid, void **out )
{
    struct gen_tearoff *impl = iface;
    return IInspectable_QueryInterface( impl->outer, iid, out );
}

static ULONG WINAPI gen_tearoff_AddRef( void *iface )
{
    struct gen_tearoff *impl = iface;
    return IInspectable_AddRef( impl->outer );
}

static ULONG WINAPI gen_tearoff_Release( void *iface )
{
    struct gen_tearoff *impl = iface;
    return IInspectable_Release( impl->outer );
}

static HRESULT WINAPI gen_tearoff_GetIids( void *iface, ULONG *count, IID **iids )
{
    struct gen_tearoff *impl = iface;
    return IInspectable_GetIids( impl->outer, count, iids );
}

static HRESULT WINAPI gen_tearoff_GetRuntimeClassName( void *iface, HSTRING *name )
{
    struct gen_tearoff *impl = iface;
    return IInspectable_GetRuntimeClassName( impl->outer, name );
}

static HRESULT WINAPI gen_tearoff_GetTrustLevel( void *iface, TrustLevel *level )
{
    *level = BaseTrust;
    return S_OK;
}

/* one of these tear-offs: the markup engine doesn't set a property through one, as that sets the property through it */
BOOL xaml_generated_is_tearoff( void *iface )
{
    return iface && (*(void ***)iface)[0] == (void *)gen_tearoff_QueryInterface;
}

#define GEN_TARGET (((struct gen_tearoff *)iface)->outer)

#define GEN_M_GET_OBJ( fn, owner, name, iid ) \
    static HRESULT WINAPI fn( void *iface, void **result ) \
    { return gen_get_object( GEN_TARGET, L ## #owner, L ## #name, iid, result ); }
/* a read-only collection (InputScope.Names, ListBox.SelectedItems): empty, of the object's own, until the app adds to
 * it, as Windows makes it with the object */
static HRESULT gen_get_vector( IInspectable *target, const WCHAR *owner, const WCHAR *name, const struct vector_iids *iids,
                               void **result )
{
    IInspectable *vector;
    HRESULT hr;

    if (FAILED(hr = gen_get_object( target, owner, name, iids->vector, result )) || *result) return hr;
    if (FAILED(hr = vector_create( iids, NULL, NULL, &vector ))) return hr;
    hr = gen_set( target, owner, name, vector );
    if (SUCCEEDED(hr)) hr = IInspectable_QueryInterface( vector, iids->vector, result );
    IInspectable_Release( vector );
    return hr;
}
#define GEN_M_GET_VECTOR( fn, owner, name, iids ) \
    static HRESULT WINAPI fn( void *iface, void **result ) \
    { return gen_get_vector( GEN_TARGET, L ## #owner, L ## #name, &iids, result ); }
#define GEN_M_GET( fn, owner, name, type, kind ) \
    static HRESULT WINAPI fn( void *iface, type *result ) \
    GEN_GET_BODY( GEN_TARGET, owner, name, gen_unbox_##kind( value, result ) )
#define GEN_M_GET_DEFAULT( fn, owner, name, type, kind, def ) \
    static HRESULT WINAPI fn( void *iface, type *result ) \
    { \
        IInspectable *value; \
        HRESULT hr; \
        if (!result) return E_POINTER; \
        *result = def; \
        if (FAILED(hr = gen_get( GEN_TARGET, L ## #owner, L ## #name, &value )) || !value) return hr; \
        hr = gen_unbox_##kind( value, result ); \
        IInspectable_Release( value ); \
        return hr; \
    }
#define GEN_M_GET_STRUCT( fn, owner, name, type, iid ) \
    static HRESULT WINAPI fn( void *iface, type *result ) \
    GEN_GET_BODY( GEN_TARGET, owner, name, gen_unbox_struct( value, &iid, result, sizeof(*result) ) )
#define GEN_M_PUT_OBJ( fn, owner, name ) \
    static HRESULT WINAPI fn( void *iface, IInspectable *value ) \
    { return gen_set( GEN_TARGET, L ## #owner, L ## #name, value ); }
#define GEN_M_PUT( fn, owner, name, type, kind ) \
    static HRESULT WINAPI fn( void *iface, type v ) \
    { IInspectable *value = NULL; return gen_set_boxed( GEN_TARGET, L ## #owner, L ## #name, gen_box_##kind( v, &value ), &value ); }
#define GEN_M_PUT_STRUCT( fn, owner, name, type, iid ) \
    static HRESULT WINAPI fn( void *iface, type v ) \
    { IInspectable *value = NULL; return gen_set_boxed( GEN_TARGET, L ## #owner, L ## #name, gen_box_struct( &iid, &v, sizeof(v), &value ), &value ); }
#define GEN_M_ADD( fn, name ) \
    static HRESULT WINAPI fn( void *iface, IUnknown *handler, EventRegistrationToken *token ) \
    { return gen_event_add( GEN_TARGET, L ## #name, handler, token ); }
#define GEN_M_REMOVE( fn, name ) \
    static HRESULT WINAPI fn( void *iface, EventRegistrationToken token ) \
    { return gen_event_remove( GEN_TARGET, L ## #name, token ); }

#define GEN_TEAROFF (void *)gen_tearoff_QueryInterface, (void *)gen_tearoff_AddRef, (void *)gen_tearoff_Release, (void *)gen_tearoff_GetIids, (void *)gen_tearoff_GetRuntimeClassName, (void *)gen_tearoff_GetTrustLevel
'''

MEMBERS_TAIL = r'''
/* what markup sets: kept where gen_get finds it (the built-in property would send it back to the markup engine) */
static void gen_markup_store( IInspectable *target, const WCHAR *owner, const WCHAR *name, IInspectable *value )
{
    IDependencyObject *key;
    IDependencyProperty *dp;
    WCHAR buf[128];

    if (!(key = gen_key( target ))) return;
    if ((dp = dp_attached( gen_attached_owner( owner, buf, ARRAY_SIZE(buf) ), name, NULL ))) dp_set_value( key, dp, value );
    IDependencyObject_Release( key );
}

/* a generated property's value, read-only ones too (RenderTargetBitmap.PixelWidth), for the other files */
void xaml_generated_store_int( IInspectable *target, const WCHAR *owner, const WCHAR *name, INT32 value )
{
    IPropertyValueStatics *statics = gen_property_values();
    IInspectable *boxed = NULL;

    if (statics && SUCCEEDED(IPropertyValueStatics_CreateInt32( statics, value, &boxed )))
    {
        gen_markup_store( target, owner, name, boxed );
        IInspectable_Release( boxed );
    }
}

static int gen_markup_cmp( const struct gen_markup_prop *prop, const WCHAR *owner, const WCHAR *name )
{
    int ret = wcscmp( owner, prop->owner );
    return ret ? ret : wcscmp( name, prop->name );
}

/* the property name of owner (a short class name) or of a class it derives from */
static const struct gen_markup_prop *gen_markup_find( const WCHAR *owner, const WCHAR *name )
{
    const WCHAR *short_name, *dot;
    WCHAR buf[128];
    UINT32 lo, hi, mid, depth, i;
    int cmp;

    for (depth = 0; owner && depth < 32; depth++)
    {
        lo = 0;
        hi = ARRAY_SIZE(gen_markup_props);
        while (lo < hi)
        {
            mid = (lo + hi) / 2;
            if (!(cmp = gen_markup_cmp( &gen_markup_props[mid], owner, name ))) return &gen_markup_props[mid];
            if (cmp < 0) hi = mid;
            else lo = mid + 1;
        }
        /* the class it derives from */
        for (i = 0, short_name = NULL; i < ARRAY_SIZE(gen_types); i++)
        {
            if (!(dot = wcsrchr( gen_types[i].name, '.' )) || wcscmp( dot + 1, owner )) continue;
            short_name = gen_types[i].parent;
            break;
        }
        if (!short_name || !(dot = wcsrchr( short_name, '.' ))) return NULL;
        lstrcpynW( buf, dot + 1, ARRAY_SIZE(buf) );
        owner = buf;
    }
    return NULL;
}

/* an enum literal ("Bottom") or literals ("Left, Top" for flags) as its value */
static BOOL gen_markup_enum( const WCHAR *literals, const WCHAR *str, INT64 *value )
{
    const WCHAR *p, *end, *name;
    WCHAR *stop;
    SIZE_T len;
    BOOL found;

    *value = 0;
    while (*str)
    {
        while (*str == ' ' || *str == ',' || *str == '|') str++;
        if (!*str) break;
        for (end = str; *end && *end != ',' && *end != '|'; end++) ;
        len = end - str;
        while (len && str[len - 1] == ' ') len--;
        found = FALSE;
        for (p = literals; p && *p; p = wcschr( p, ';' ) ? wcschr( p, ';' ) + 1 : NULL)
        {
            name = p;
            if (!(p = wcschr( p, '=' ))) break;
            if (p - name == len && !wcsnicmp( name, str, len ))
            {
                *value |= wcstol( p + 1, NULL, 10 );
                found = TRUE;
                break;
            }
        }
        if (!found)
        {
            INT64 number = wcstol( str, &stop, 10 );
            if (stop == str) return FALSE;
            *value |= number;
        }
        str = end;
    }
    return TRUE;
}

static int gen_enum_cmp( const void *key, const void *entry )
{
    return wcscmp( key, *(const WCHAR *const *)entry );
}

/* a Windows.UI.Xaml enum's value from markup's name ("Group") or number, for app properties of that type; FALSE
 * for another type or a name it doesn't have */
BOOL xaml_generated_enum( const WCHAR *type, const WCHAR *str, INT32 *value )
{
    const WCHAR *const *entry;
    INT64 number;

    if (!(entry = bsearch( type, gen_enums, ARRAY_SIZE(gen_enums), sizeof(gen_enums[0]), gen_enum_cmp ))) return FALSE;
    if (!gen_markup_enum( entry[1], str, &number )) return FALSE;
    *value = number;
    return TRUE;
}

/* markup sets a property of a class whose interfaces are generated: owner's (or a base class's) name to str (a
 * string), number (has_number: a number or a boolean), or object (is_object, may be NULL); FALSE if it isn't one */
BOOL xaml_generated_set_markup( IInspectable *target, const WCHAR *owner, const WCHAR *name, const WCHAR *str,
                                BOOL has_number, double number, BOOL is_object, IInspectable *object )
{
    const struct gen_markup_prop *prop = gen_markup_find( owner, name );
    IPropertyValueStatics *statics = gen_property_values();
    IInspectable *value = NULL;
    HSTRING string = NULL;
    INT64 integer = 0;
    double real = 0;
    BOOL flag = FALSE;
    HRESULT hr = E_FAIL;

    if (!prop || !statics) return FALSE;
    TRACE( "%s.%s (%s.%s): %s %f object %p.\n", debugstr_w(owner), debugstr_w(name), debugstr_w(prop->owner),
           debugstr_w(prop->name), debugstr_w(str), number, object );
    if (is_object)
    {
        if (object && prop->kind != GEN_MARKUP_OBJECT && prop->kind != GEN_MARKUP_TYPED) return FALSE;
        gen_markup_store( target, prop->owner, prop->name, object );
        return TRUE;
    }
    switch (prop->kind)
    {
    case GEN_MARKUP_TYPED:
        return FALSE;
    case GEN_MARKUP_OBJECT:
    case GEN_MARKUP_STRING:
        if (!str) return FALSE;
        if (SUCCEEDED(WindowsCreateString( str, wcslen( str ), &string )))
            hr = IPropertyValueStatics_CreateString( statics, string, &value );
        WindowsDeleteString( string );
        break;
    case GEN_MARKUP_BOOLEAN:
        if (has_number) flag = number != 0;
        else if (str) flag = !wcsicmp( str, L"True" ) || !wcscmp( str, L"1" );
        else return FALSE;
        hr = IPropertyValueStatics_CreateBoolean( statics, flag, &value );
        break;
    case GEN_MARKUP_INT32:
    case GEN_MARKUP_UINT32:
    case GEN_MARKUP_INT64:
        if (has_number) integer = (INT64)number;
        else if (!str || !gen_markup_enum( prop->literals, str, &integer )) return FALSE;
        if (prop->kind == GEN_MARKUP_INT32) hr = IPropertyValueStatics_CreateInt32( statics, integer, &value );
        else if (prop->kind == GEN_MARKUP_UINT32) hr = IPropertyValueStatics_CreateUInt32( statics, integer, &value );
        else hr = IPropertyValueStatics_CreateInt64( statics, integer, &value );
        break;
    case GEN_MARKUP_DOUBLE:
    case GEN_MARKUP_SINGLE:
        if (has_number) real = number;
        else if (!str) return FALSE;
        else if (!wcsicmp( str, L"Auto" ) || !wcsicmp( str, L"NaN" )) real = NAN;
        else if (!wcsicmp( str, L"Infinity" )) real = INFINITY;
        else if (!wcsicmp( str, L"-Infinity" )) real = -INFINITY;
        else real = wcstod( str, NULL );
        if (prop->kind == GEN_MARKUP_DOUBLE) hr = IPropertyValueStatics_CreateDouble( statics, real, &value );
        else hr = IPropertyValueStatics_CreateSingle( statics, real, &value );
        break;
    }
    if (FAILED(hr)) return FALSE;
    gen_markup_store( target, prop->owner, prop->name, value );
    IInspectable_Release( value );
    return TRUE;
}
static int __cdecl gen_type_cmp( const void *a, const void *b )
{
    return wcscmp( a, ((const struct gen_type *)b)->name );
}

/* an interface of class_name (or a class it derives from) that only has generated members, as a tear-off on outer */
BOOL xaml_generated_query( const WCHAR *class_name, IInspectable *outer, void **tearoffs, REFIID iid, void **out )
{
    struct gen_tearoff *impl;
    const struct gen_type *type;
    UINT i;

    for (impl = *tearoffs; impl; impl = impl->next)
    {
        if (!IsEqualGUID( iid, impl->iid )) continue;
        IInspectable_AddRef( outer );
        *out = impl;
        return TRUE;
    }
    while (class_name && (type = bsearch( class_name, gen_types, ARRAY_SIZE(gen_types), sizeof(*type), gen_type_cmp )))
    {
        for (i = 0; i < type->count; i++)
        {
            if (!IsEqualGUID( iid, type->ifaces[i].iid )) continue;
            if (!(impl = calloc( 1, sizeof(*impl) ))) return FALSE;
            impl->vtbl = type->ifaces[i].vtbl;
            impl->outer = outer;
            impl->iid = type->ifaces[i].iid;
            impl->next = *tearoffs;
            *tearoffs = impl;
            IInspectable_AddRef( outer );
            TRACE( "%s %s: generated tear-off %p.\n", debugstr_w(class_name), debugstr_guid(iid), impl );
            *out = impl;
            return TRUE;
        }
        class_name = type->parent;
    }
    return FALSE;
}

/* the element is going away */
void xaml_generated_free_tearoffs( void *tearoffs )
{
    struct gen_tearoff *impl = tearoffs, *next;

    for (; impl; impl = next)
    {
        next = impl->next;
        free( impl );
    }
}
'''

TAIL = r'''
static int __cdecl gen_class_cmp( const void *a, const void *b )
{
    return wcscmp( a, ((const struct gen_class *)b)->name );
}

/* the activation factory of a class, with its generated static interfaces added to inner's (inner may be NULL);
 * returns the class's factory, or inner unchanged for a class without any */
IActivationFactory *xaml_generated_statics( const WCHAR *class_name, IActivationFactory *inner )
{
    static struct gen_factory *factories[ARRAY_SIZE(gen_classes)];
    const struct gen_class *cls;
    struct gen_factory *impl;
    UINT i, index;

    if (!(cls = bsearch( class_name, gen_classes, ARRAY_SIZE(gen_classes), sizeof(*cls), gen_class_cmp ))) return inner;
    index = cls - gen_classes;
    if ((impl = factories[index]))
    {
        if (!impl->inner && inner) impl->inner = inner;   /* made first by xaml_generated_statics_query */
        return &impl->IActivationFactory_iface;
    }
    if (!(impl = calloc( 1, sizeof(*impl) ))) return inner;
    impl->IActivationFactory_iface.lpVtbl = &gen_factory_vtbl;
    impl->inner = inner;   /* the built-in factories are never released */
    impl->cls = cls;
    for (i = 0; i < cls->count; i++)
    {
        impl->ifaces[i].vtbl = cls->ifaces[i].vtbl;
        impl->ifaces[i].outer = impl;
    }
    if (InterlockedCompareExchangePointer( (void **)&factories[index], impl, NULL ))
    {
        free( impl );
        impl = factories[index];
    }
    TRACE( "%s: %u generated static interfaces\n", debugstr_w(class_name), cls->count );
    return &impl->IActivationFactory_iface;
}

/* one of the class's generated static interfaces, for a built-in factory asked for it through one of its own
 * interfaces (an app's ItemsControlFactory, then IItemsControlStatics on it); FALSE if the class has no such one */
BOOL xaml_generated_statics_query( const WCHAR *class_name, REFIID iid, void **out )
{
    const struct gen_class *cls;
    IActivationFactory *factory;
    UINT i;

    if (!(cls = bsearch( class_name, gen_classes, ARRAY_SIZE(gen_classes), sizeof(*cls), gen_class_cmp ))) return FALSE;
    for (i = 0; i < cls->count; i++) if (IsEqualGUID( iid, cls->ifaces[i].iid )) break;
    if (i == cls->count || !(factory = xaml_generated_statics( class_name, NULL ))) return FALSE;
    return SUCCEEDED(IActivationFactory_QueryInterface( factory, iid, out ));
}
'''


def main():
    if len(sys.argv) < 3: sys.exit(__doc__)
    g = Gen(sys.argv[1], sys.argv[2])
    classes, bodies = g.run()
    types, member_bodies = g.members()
    if '--classes' in sys.argv:
        for full, _ in classes:
            if full not in g.registered: print(full)
        return
    if '--classes-idl' in sys.argv:
        sys.stdout.write(XAML_MARKER + '\n' + classes_idl_section([full for full, _ in classes if full not in g.registered],
                                             os.path.join(sys.argv[2], 'include')))
        return
    maxif = max(len(e) for _, e in classes)
    out = [HEADER]
    out.append(g.struct_defs())
    out.append('')
    for name, guid in g.guids.items():
        if name.startswith('IID_'): out.append('#undef %s' % name)   # the header's short name for its own IID
        out.append(guid_c(name, guid))
    for name, init in g.vector_tables.items():
        out.append('static const struct vector_iids %s = %s;' % (name, init))
    out.append(RUNTIME)
    used_kinds = set(re.findall(r'gen_(?:un)?box_(\w+)\(', ''.join(bodies + member_bodies)))
    used_kinds |= set(re.findall(r'GEN_[AM]_(?:GET|PUT)\( \w+, \w+, \w+, \w+, (\w+) \)', ''.join(bodies + member_bodies)))
    used_kinds |= set(re.findall(r'GEN_M_GET_DEFAULT\( \w+, \w+, \w+, \w+, (\w+),', ''.join(bodies + member_bodies)))
    for kind, ct in sorted({(BOXABLE.get(c), c) for c in BOXABLE}):
        if kind not in used_kinds: continue
        if ct in ('gen_Point', 'gen_Size', 'gen_Rect', 'gen_TimeSpan', 'gen_DateTime'):
            real = {'gen_Point': 'Point', 'gen_Size': 'Size', 'gen_Rect': 'Rect', 'gen_TimeSpan': 'TimeSpan',
                    'gen_DateTime': 'DateTime'}[ct]
            out.append('GEN_BOX_STRUCT( %s, %s, %s )' % (kind, ct, real))
        else:
            out.append('GEN_BOX( %s, %s )' % (kind, ct))
    out.append('')
    out.append('#define GEN_MAX_IFACES %d' % maxif)
    out.append('\nstruct gen_class\n{\n    const WCHAR *name;\n    UINT count;\n    struct { const GUID *iid; void **vtbl; } ifaces[GEN_MAX_IFACES];\n};')
    out.append(FACTORY)
    out.append('/* ---- the methods ---- */\n')
    out.extend(bodies)
    for full, entries in classes:
        for s, cname, fns in entries:
            out.append('static void *gen_%s_vtbl[] =\n{\n    GEN_IINSPECTABLE,\n%s\n};\n' % (
                cname, ',\n'.join('    (void *)%s' % f for f in fns)))
    out.append('static const struct gen_class gen_classes[] =\n{')
    for full, entries in sorted(classes, key=lambda c: [ord(ch) for ch in c[0]]):
        out.append('    { L"%s", %d, {' % (full, len(entries)))
        for s, cname, fns in entries:
            out.append('        { &IID_%s, gen_%s_vtbl },' % (cname, cname))
        out.append('    } },')
    out.append('};')
    out.append(TAIL)
    out.append(MEMBERS)
    out.extend(member_bodies)
    for full, parent, entries in types:
        for s, cname, fns in entries:
            out.append('static void *gen_%s_vtbl[] =\n{\n    GEN_TEAROFF,\n%s\n};\n' % (
                cname, ',\n'.join('    (void *)%s' % f for f in fns)))
    out.append('struct gen_type_iface\n{\n    const GUID *iid;\n    void **vtbl;\n};\n\nstruct gen_type\n{\n    const WCHAR *name;\n'
               '    const WCHAR *parent;\n    UINT count;\n    const struct gen_type_iface *ifaces;\n};\n')
    for full, parent, entries in types:
        if not entries: continue
        out.append('static const struct gen_type_iface gen_%s_ifaces[] =\n{' % full.replace('.', '_'))
        for s, cname, fns in entries:
            out.append('    { &IID_%s, gen_%s_vtbl },' % (cname, cname))
        out.append('};')
    out.append('\nstatic const struct gen_type gen_types[] =\n{')
    for full, parent, entries in sorted(types, key=lambda c: [ord(ch) for ch in c[0]]):
        out.append('    { L"%s", %s, %d, %s },' % (full, 'L"%s"' % parent if parent else 'NULL', len(entries),
                                                  'gen_%s_ifaces' % full.replace('.', '_') if entries else 'NULL'))
    out.append('};')
    out.append(g.markup_table())
    out.append(MEMBERS_TAIL)
    text = '\n'.join(out)
    # bodies of functions no table uses (an interface left out) are dropped by the compiler only if static & unused:
    # remove them here instead
    used = set(re.findall(r'\(void \*\)(gen_\w+)', text))
    def keep(m):
        return m.group(0) if m.group(1) in used else ''
    text = re.sub(r'static HRESULT WINAPI (gen_(?!factory_)\w+)\( void \*iface.*?\n\}\n', keep, text, flags=re.S)
    text = re.sub(r'GEN_(?:DP|A_\w+)\( (\w+),[^\n]*\)\n', keep, text)
    sys.stdout.write(text)


if __name__ == '__main__':
    main()
