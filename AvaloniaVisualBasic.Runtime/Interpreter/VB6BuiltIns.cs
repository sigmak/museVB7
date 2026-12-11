using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AvaloniaVisualBasic.Runtime.BuiltinTypes;
using Classic.CommonControls.Dialogs;

namespace AvaloniaVisualBasic.Runtime.Interpreter;

public class VB6BuiltIns
{
    private readonly IBasicStandardLibrary stdLib;

    private static Dictionary<string, Vb6Value> builtInConstants = new Dictionary<string, Vb6Value>(StringComparer.OrdinalIgnoreCase)
    {
        ["vb3DDKShadow"] = -2147483627,
        ["vb3DFace"] = -2147483633,
        ["vb3DHighlight"] = -2147483628,
        ["vb3DLight"] = -2147483626,
        ["vb3DShadow"] = -2147483632,
        ["vbActiveBorder"] = -2147483638,
        ["vbActiveTitleBar"] = -2147483646,
        ["vbActiveTitleBarText"] = -2147483639,
        ["vbAddNew"] = 2,
        ["vbAlignBottom"] = 2,
        ["vbAlignLeft"] = 3,
        ["vbAlignNone"] = 0,
        ["vbAlignRight"] = 4,
        ["vbAlignTop"] = 1,
        ["vbAltMask"] = 4,
        ["vbAppTaskManager"] = 3,
        ["vbAppWindows"] = 2,
        ["vbApplicationWorkspace"] = -2147483636,
        ["vbArrangeIcons"] = 3,
        ["vbArrow"] = 1,
        ["vbArrowHourglass"] = 13,
        ["vbArrowQuestion"] = 14,
        ["vbAsyncReadForceUpdate"] = 16,
        ["vbAsyncReadGetFromCacheIfNetFail"] = 524288,
        ["vbAsyncReadOfflineOperation"] = 8,
        ["vbAsyncReadResynchronize"] = 512,
        ["vbAsyncReadSynchronousDownload"] = 1,
        ["vbAsyncStatusCodeBeginDownloadData"] = 4,
        ["vbAsyncStatusCodeBeginSyncOperation"] = 15,
        ["vbAsyncStatusCodeCacheFileNameAvailable"] = 14,
        ["vbAsyncStatusCodeConnecting"] = 2,
        ["vbAsyncStatusCodeDownloadingData"] = 5,
        ["vbAsyncStatusCodeEndDownloadData"] = 6,
        ["vbAsyncStatusCodeEndSyncOperation"] = 16,
        ["vbAsyncStatusCodeError"] = 0,
        ["vbAsyncStatusCodeFindingResource"] = 1,
        ["vbAsyncStatusCodeMIMETypeAvailable"] = 13,
        ["vbAsyncStatusCodeRedirecting"] = 3,
        ["vbAsyncStatusCodeSendingRequest"] = 11,
        ["vbAsyncStatusCodeUsingCachedCopy"] = 10,
        ["vbAsyncTypeByteArray"] = 2,
        ["vbAsyncTypeFile"] = 1,
        ["vbAsyncTypePicture"] = 0,
        ["vbAutomatic"] = 1,
        ["vbBOF"] = 1,
        ["vbBSDash"] = 2,
        ["vbBSDashDot"] = 4,
        ["vbBSDashDotDot"] = 5,
        ["vbBSDot"] = 3,
        ["vbBSInsideSolid"] = 6,
        ["vbBSNone"] = 0,
        ["vbBSSolid"] = 1,
        ["vbBeginDrag"] = 1,
        ["vbBlack"] = 0,
        ["vbBlackness"] = 1,
        ["vbBlue"] = 16711680,
        ["vbBoth"] = 3,
        ["vbBringToFront"] = 0,
        ["vbButtonFace"] = -2147483633,
        ["vbButtonGraphical"] = 1,
        ["vbButtonShadow"] = -2147483632,
        ["vbButtonStandard"] = 0,
        ["vbButtonText"] = -2147483630,
        ["vbCFBitmap"] = 2,
        ["vbCFDIB"] = 8,
        ["vbCFEMetafile"] = 14,
        ["vbCFFiles"] = 15,
        ["vbCFLink"] = -16640,
        ["vbCFMetafile"] = 3,
        ["vbCFPalette"] = 9,
        ["vbCFRTF"] = -16639,
        ["vbCFText"] = 1,
        ["vbCancel"] = 0,
        ["vbCascade"] = 0,
        ["vbCenter"] = 2,
        ["vbCentimeters"] = 7,
        ["vbCharacters"] = 4,
        ["vbChecked"] = 1,
        ["vbCold"] = 2,
        ["vbComboDropdown"] = 0,
        ["vbComboDropdownList"] = 2,
        ["vbComboSimple"] = 1,
        ["vbContainerPosition"] = 9,
        ["vbContainerSize"] = 10,
        ["vbCopyPen"] = 13,
        ["vbCross"] = 6,
        ["vbCrosshair"] = 2,
        ["vbCtrlMask"] = 2,
        ["vbCustom"] = 99,
        ["vbCyan"] = 16776960,
        ["vbDDESourceClosed"] = 6,
        ["vbDash"] = 1,
        ["vbDashDot"] = 3,
        ["vbDashDotDot"] = 4,
        ["vbDataActionAddNew"] = 5,
        ["vbDataActionBookmark"] = 9,
        ["vbDataActionCancel"] = 0,
        ["vbDataActionClose"] = 10,
        ["vbDataActionDelete"] = 7,
        ["vbDataActionFind"] = 8,
        ["vbDataActionMoveFirst"] = 1,
        ["vbDataActionMoveLast"] = 4,
        ["vbDataActionMoveNext"] = 3,
        ["vbDataActionMovePrevious"] = 2,
        ["vbDataActionUnload"] = 11,
        ["vbDataActionUpdate"] = 6,
        ["vbDataErrContinue"] = 0,
        ["vbDataErrDisplay"] = 1,
        ["vbDataTransferFailed"] = 8,
        ["vbDefault"] = 0,
        ["vbDesktop"] = -2147483647,
        ["vbDiagonalCross"] = 7,
        ["vbDot"] = 2,
        ["vbDownwardDiagonal"] = 5,
        ["vbDropEffectCopy"] = 1,
        ["vbDropEffectMove"] = 2,
        ["vbDropEffectNone"] = 0,
        ["vbDropEffectScroll"] = -2147483648,
        ["vbDstInvert"] = 5570569,
        ["vbEOF"] = 1,
        ["vbEndDrag"] = 2,
        ["vbEnter"] = 0,
        ["vbExtender"] = 1,
        ["vbFSSolid"] = 0,
        ["vbFSTransparent"] = 1,
        ["vbFixedDialog"] = 3,
        ["vbFixedDouble"] = 3,
        ["vbFixedSingle"] = 1,
        ["vbFixedToolWindow"] = 4,
        ["vbFormCode"] = 1,
        ["vbFormControlMenu"] = 0,
        ["vbFormMDIForm"] = 4,
        ["vbFormOwner"] = 5,
        ["vbGrayText"] = -2147483631,
        ["vbGrayed"] = 2,
        ["vbGreen"] = 65280,
        ["vbHighlight"] = -2147483635,
        ["vbHighlightText"] = -2147483634,
        ["vbHimetric"] = 8,
        ["vbHitResultClose"] = 2,
        ["vbHitResultHit"] = 3,
        ["vbHitResultOutside"] = 0,
        ["vbHitResultTransparent"] = 1,
        ["vbHorizontal"] = 1,
        ["vbHorizontalLine"] = 2,
        ["vbHot"] = 1,
        ["vbHourglass"] = 11,
        ["vbIbeam"] = 3,
        ["vbIconPointer"] = 4,
        ["vbInactiveBorder"] = -2147483637,
        ["vbInactiveCaptionText"] = -2147483629,
        ["vbInactiveTitleBar"] = -2147483645,
        ["vbInactiveTitleBarText"] = -2147483629,
        ["vbInches"] = 5,
        ["vbInfoBackground"] = -2147483624,
        ["vbInfoText"] = -2147483625,
        ["vbInsideSolid"] = 6,
        ["vbInvert"] = 6,
        ["vbInvisible"] = 5,
        ["vbKey0"] = 48,
        ["vbKey1"] = 49,
        ["vbKey2"] = 50,
        ["vbKey3"] = 51,
        ["vbKey4"] = 52,
        ["vbKey5"] = 53,
        ["vbKey6"] = 54,
        ["vbKey7"] = 55,
        ["vbKey8"] = 56,
        ["vbKey9"] = 57,
        ["vbKeyA"] = 65,
        ["vbKeyAdd"] = 107,
        ["vbKeyB"] = 66,
        ["vbKeyBack"] = 8,
        ["vbKeyC"] = 67,
        ["vbKeyCancel"] = 3,
        ["vbKeyCapital"] = 20,
        ["vbKeyClear"] = 12,
        ["vbKeyControl"] = 17,
        ["vbKeyD"] = 68,
        ["vbKeyDecimal"] = 110,
        ["vbKeyDelete"] = 46,
        ["vbKeyDivide"] = 111,
        ["vbKeyDown"] = 40,
        ["vbKeyE"] = 69,
        ["vbKeyEnd"] = 35,
        ["vbKeyEscape"] = 27,
        ["vbKeyExecute"] = 43,
        ["vbKeyF"] = 70,
        ["vbKeyF1"] = 112,
        ["vbKeyF10"] = 121,
        ["vbKeyF11"] = 122,
        ["vbKeyF12"] = 123,
        ["vbKeyF13"] = 124,
        ["vbKeyF14"] = 125,
        ["vbKeyF15"] = 126,
        ["vbKeyF16"] = 127,
        ["vbKeyF2"] = 113,
        ["vbKeyF3"] = 114,
        ["vbKeyF4"] = 115,
        ["vbKeyF5"] = 116,
        ["vbKeyF6"] = 117,
        ["vbKeyF7"] = 118,
        ["vbKeyF8"] = 119,
        ["vbKeyF9"] = 120,
        ["vbKeyG"] = 71,
        ["vbKeyH"] = 72,
        ["vbKeyHelp"] = 47,
        ["vbKeyHome"] = 36,
        ["vbKeyI"] = 73,
        ["vbKeyInsert"] = 45,
        ["vbKeyJ"] = 74,
        ["vbKeyK"] = 75,
        ["vbKeyL"] = 76,
        ["vbKeyLButton"] = 1,
        ["vbKeyLeft"] = 37,
        ["vbKeyM"] = 77,
        ["vbKeyMButton"] = 4,
        ["vbKeyMenu"] = 18,
        ["vbKeyMultiply"] = 106,
        ["vbKeyN"] = 78,
        ["vbKeyNumlock"] = 144,
        ["vbKeyNumpad0"] = 96,
        ["vbKeyNumpad1"] = 97,
        ["vbKeyNumpad2"] = 98,
        ["vbKeyNumpad3"] = 99,
        ["vbKeyNumpad4"] = 100,
        ["vbKeyNumpad5"] = 101,
        ["vbKeyNumpad6"] = 102,
        ["vbKeyNumpad7"] = 103,
        ["vbKeyNumpad8"] = 104,
        ["vbKeyNumpad9"] = 105,
        ["vbKeyO"] = 79,
        ["vbKeyP"] = 80,
        ["vbKeyPageDown"] = 34,
        ["vbKeyPageUp"] = 33,
        ["vbKeyPause"] = 19,
        ["vbKeyPrint"] = 42,
        ["vbKeyQ"] = 81,
        ["vbKeyR"] = 82,
        ["vbKeyRButton"] = 2,
        ["vbKeyReturn"] = 13,
        ["vbKeyRight"] = 39,
        ["vbKeyS"] = 83,
        ["vbKeyScrollLock"] = 145,
        ["vbKeySelect"] = 41,
        ["vbKeySeparator"] = 108,
        ["vbKeyShift"] = 16,
        ["vbKeySnapshot"] = 44,
        ["vbKeySpace"] = 32,
        ["vbKeySubtract"] = 109,
        ["vbKeyT"] = 84,
        ["vbKeyTab"] = 9,
        ["vbKeyU"] = 85,
        ["vbKeyUp"] = 38,
        ["vbKeyV"] = 86,
        ["vbKeyW"] = 87,
        ["vbKeyX"] = 88,
        ["vbKeyY"] = 89,
        ["vbKeyZ"] = 90,
        ["vbLPColor"] = 3,
        ["vbLPCustom"] = 4,
        ["vbLPDefault"] = 0,
        ["vbLPLarge"] = 1,
        ["vbLPLargeShell"] = 3,
        ["vbLPMonochrome"] = 1,
        ["vbLPSmall"] = 0,
        ["vbLPSmallShell"] = 2,
        ["vbLPVGAColor"] = 2,
        ["vbLeave"] = 1,
        ["vbLeftButton"] = 1,
        ["vbLeftJustify"] = 0,
        ["vbLinkAutomatic"] = 1,
        ["vbLinkManual"] = 2,
        ["vbLinkNone"] = 0,
        ["vbLinkNotify"] = 3,
        ["vbLinkSource"] = 1,
        ["vbListBoxCheckbox"] = 1,
        ["vbListBoxStandard"] = 0,
        ["vbLogAuto"] = 0,
        ["vbLogEventTypeError"] = 1,
        ["vbLogEventTypeInformation"] = 4,
        ["vbLogEventTypeWarning"] = 2,
        ["vbLogOff"] = 1,
        ["vbLogOverwrite"] = 16,
        ["vbLogThreadID"] = 32,
        ["vbLogToFile"] = 2,
        ["vbLogToNT"] = 3,
        ["vbMagenta"] = 16711935,
        ["vbManual"] = 0,
        ["vbMaskNotPen"] = 3,
        ["vbMaskPen"] = 9,
        ["vbMaskPenNot"] = 5,
        ["vbMaximized"] = 2,
        ["vbMenuAccelAltBksp"] = 75,
        ["vbMenuAccelCtrlA"] = 1,
        ["vbMenuAccelCtrlB"] = 2,
        ["vbMenuAccelCtrlC"] = 3,
        ["vbMenuAccelCtrlD"] = 4,
        ["vbMenuAccelCtrlE"] = 5,
        ["vbMenuAccelCtrlF"] = 6,
        ["vbMenuAccelCtrlF1"] = 38,
        ["vbMenuAccelCtrlF11"] = 47,
        ["vbMenuAccelCtrlF12"] = 48,
        ["vbMenuAccelCtrlF2"] = 39,
        ["vbMenuAccelCtrlF3"] = 40,
        ["vbMenuAccelCtrlF4"] = 41,
        ["vbMenuAccelCtrlF5"] = 42,
        ["vbMenuAccelCtrlF6"] = 43,
        ["vbMenuAccelCtrlF7"] = 44,
        ["vbMenuAccelCtrlF8"] = 45,
        ["vbMenuAccelCtrlF9"] = 46,
        ["vbMenuAccelCtrlG"] = 7,
        ["vbMenuAccelCtrlH"] = 8,
        ["vbMenuAccelCtrlI"] = 9,
        ["vbMenuAccelCtrlIns"] = 71,
        ["vbMenuAccelCtrlJ"] = 10,
        ["vbMenuAccelCtrlK"] = 11,
        ["vbMenuAccelCtrlL"] = 12,
        ["vbMenuAccelCtrlM"] = 13,
        ["vbMenuAccelCtrlN"] = 14,
        ["vbMenuAccelCtrlO"] = 15,
        ["vbMenuAccelCtrlP"] = 16,
        ["vbMenuAccelCtrlQ"] = 17,
        ["vbMenuAccelCtrlR"] = 18,
        ["vbMenuAccelCtrlS"] = 19,
        ["vbMenuAccelCtrlT"] = 20,
        ["vbMenuAccelCtrlU"] = 21,
        ["vbMenuAccelCtrlV"] = 22,
        ["vbMenuAccelCtrlW"] = 23,
        ["vbMenuAccelCtrlX"] = 24,
        ["vbMenuAccelCtrlY"] = 25,
        ["vbMenuAccelCtrlZ"] = 26,
        ["vbMenuAccelDel"] = 73,
        ["vbMenuAccelF1"] = 27,
        ["vbMenuAccelF11"] = 36,
        ["vbMenuAccelF12"] = 37,
        ["vbMenuAccelF2"] = 28,
        ["vbMenuAccelF3"] = 29,
        ["vbMenuAccelF4"] = 30,
        ["vbMenuAccelF5"] = 31,
        ["vbMenuAccelF6"] = 32,
        ["vbMenuAccelF7"] = 33,
        ["vbMenuAccelF8"] = 34,
        ["vbMenuAccelF9"] = 35,
        ["vbMenuAccelShfitF2"] = 50,
        ["vbMenuAccelShiftCtrlF1"] = 60,
        ["vbMenuAccelShiftCtrlF11"] = 69,
        ["vbMenuAccelShiftCtrlF12"] = 70,
        ["vbMenuAccelShiftCtrlF2"] = 61,
        ["vbMenuAccelShiftCtrlF3"] = 62,
        ["vbMenuAccelShiftCtrlF4"] = 63,
        ["vbMenuAccelShiftCtrlF5"] = 64,
        ["vbMenuAccelShiftCtrlF6"] = 65,
        ["vbMenuAccelShiftCtrlF7"] = 66,
        ["vbMenuAccelShiftCtrlF8"] = 67,
        ["vbMenuAccelShiftCtrlF9"] = 68,
        ["vbMenuAccelShiftDel"] = 74,
        ["vbMenuAccelShiftF1"] = 49,
        ["vbMenuAccelShiftF11"] = 58,
        ["vbMenuAccelShiftF12"] = 59,
        ["vbMenuAccelShiftF3"] = 51,
        ["vbMenuAccelShiftF4"] = 52,
        ["vbMenuAccelShiftF5"] = 53,
        ["vbMenuAccelShiftF6"] = 54,
        ["vbMenuAccelShiftF7"] = 55,
        ["vbMenuAccelShiftF8"] = 56,
        ["vbMenuAccelShiftF9"] = 57,
        ["vbMenuAccelShiftIns"] = 72,
        ["vbMenuBar"] = -2147483644,
        ["vbMenuText"] = -2147483641,
        ["vbMergeCopy"] = 12583114,
        ["vbMergeNotPen"] = 12,
        ["vbMergePaint"] = 12255782,
        ["vbMergePen"] = 15,
        ["vbMergePenNot"] = 14,
        ["vbMiddleButton"] = 4,
        ["vbMillimeters"] = 6,
        ["vbMinimized"] = 1,
        ["vbModal"] = 1,
        ["vbModeless"] = 0,
        ["vbMoveFirst"] = 0,
        ["vbMoveLast"] = 0,
        ["vbMultiSelectExtended"] = 2,
        ["vbMultiSelectNone"] = 0,
        ["vbMultiSelectSimple"] = 1,
        ["vbNoDrop"] = 12,
        ["vbNoExtender"] = 0,
        ["vbNop"] = 11,
        ["vbNormal"] = 0,
        ["vbNotCopyPen"] = 4,
        ["vbNotMaskPen"] = 8,
        ["vbNotMergePen"] = 2,
        ["vbNotSrcCopy"] = 3342344,
        ["vbNotSrcErase"] = 1114278,
        ["vbNotXorPen"] = 10,
        ["vbOLEActivateAuto"] = 3,
        ["vbOLEActivateDoubleclick"] = 2,
        ["vbOLEActivateGetFocus"] = 1,
        ["vbOLEActivateManual"] = 0,
        ["vbOLEAutomatic"] = 0,
        ["vbOLEChanged"] = 0,
        ["vbOLEClosed"] = 2,
        ["vbOLEDiscardUndoState"] = -6,
        ["vbOLEDisplayContent"] = 0,
        ["vbOLEDisplayIcon"] = 1,
        ["vbOLEDragAutomatic"] = 1,
        ["vbOLEDragManual"] = 0,
        ["vbOLEDropAutomatic"] = 2,
        ["vbOLEDropManual"] = 1,
        ["vbOLEDropNone"] = 0,
        ["vbOLEEither"] = 2,
        ["vbOLEEmbedded"] = 1,
        ["vbOLEFlagChecked"] = 8,
        ["vbOLEFlagDisabled"] = 2,
        ["vbOLEFlagGrayed"] = 1,
        ["vbOLEFlagSeparator"] = 2048,
        ["vbOLEFrozen"] = 1,
        ["vbOLEHide"] = -3,
        ["vbOLEInPlaceActivate"] = -5,
        ["vbOLELinked"] = 0,
        ["vbOLEManual"] = 2,
        ["vbOLEMiscFlagDisableInPlace"] = 2,
        ["vbOLEMiscFlagMemStorage"] = 1,
        ["vbOLENone"] = 3,
        ["vbOLEOpen"] = -2,
        ["vbOLEPrimary"] = 0,
        ["vbOLERenamed"] = 3,
        ["vbOLESaved"] = 1,
        ["vbOLEShow"] = -1,
        ["vbOLESizeAutoSize"] = 2,
        ["vbOLESizeClip"] = 0,
        ["vbOLESizeStretch"] = 1,
        ["vbOLESizeZoom"] = 3,
        ["vbOLEUIActivate"] = -4,
        ["vbOver"] = 2,
        ["vbPRBNAuto"] = 7,
        ["vbPRBNCassette"] = 14,
        ["vbPRBNEnvManual"] = 6,
        ["vbPRBNEnvelope"] = 5,
        ["vbPRBNLargeCapacity"] = 11,
        ["vbPRBNLargeFmt"] = 10,
        ["vbPRBNLower"] = 2,
        ["vbPRBNManual"] = 4,
        ["vbPRBNMiddle"] = 3,
        ["vbPRBNSmallFmt"] = 9,
        ["vbPRBNTractor"] = 8,
        ["vbPRBNUpper"] = 1,
        ["vbPRCMColor"] = 2,
        ["vbPRCMMonochrome"] = 1,
        ["vbPRDPHorizontal"] = 2,
        ["vbPRDPSimplex"] = 1,
        ["vbPRDPVertical"] = 3,
        ["vbPRORLandscape"] = 2,
        ["vbPRORPortrait"] = 1,
        ["vbPRPQDraft"] = -1,
        ["vbPRPQHigh"] = -4,
        ["vbPRPQLow"] = -2,
        ["vbPRPQMedium"] = -3,
        ["vbPRPS10x14"] = 16,
        ["vbPRPS11x17"] = 17,
        ["vbPRPSA3"] = 8,
        ["vbPRPSA4"] = 9,
        ["vbPRPSA4Small"] = 10,
        ["vbPRPSA5"] = 11,
        ["vbPRPSB4"] = 12,
        ["vbPRPSB5"] = 13,
        ["vbPRPSCSheet"] = 24,
        ["vbPRPSDSheet"] = 25,
        ["vbPRPSESheet"] = 26,
        ["vbPRPSEnv10"] = 20,
        ["vbPRPSEnv11"] = 21,
        ["vbPRPSEnv12"] = 22,
        ["vbPRPSEnv14"] = 23,
        ["vbPRPSEnv9"] = 19,
        ["vbPRPSEnvB4"] = 33,
        ["vbPRPSEnvB5"] = 34,
        ["vbPRPSEnvB6"] = 35,
        ["vbPRPSEnvC3"] = 29,
        ["vbPRPSEnvC4"] = 30,
        ["vbPRPSEnvC5"] = 28,
        ["vbPRPSEnvC6"] = 31,
        ["vbPRPSEnvC65"] = 32,
        ["vbPRPSEnvDL"] = 27,
        ["vbPRPSEnvItaly"] = 36,
        ["vbPRPSEnvMonarch"] = 37,
        ["vbPRPSEnvPersonal"] = 38,
        ["vbPRPSExecutive"] = 7,
        ["vbPRPSFanfoldLglGerman"] = 41,
        ["vbPRPSFanfoldStdGerman"] = 40,
        ["vbPRPSFanfoldUS"] = 39,
        ["vbPRPSFolio"] = 14,
        ["vbPRPSLedger"] = 4,
        ["vbPRPSLegal"] = 5,
        ["vbPRPSLetter"] = 1,
        ["vbPRPSLetterSmall"] = 2,
        ["vbPRPSNote"] = 18,
        ["vbPRPSQuarto"] = 15,
        ["vbPRPSStatement"] = 6,
        ["vbPRPSTabloid"] = 3,
        ["vbPRPSUser"] = 256,
        ["vbPaletteModeContainer"] = 3,
        ["vbPaletteModeCustom"] = 2,
        ["vbPaletteModeHalftone"] = 0,
        ["vbPaletteModeNone"] = 4,
        ["vbPaletteModeObject"] = 5,
        ["vbPaletteModeUseZOrder"] = 1,
        ["vbPatCopy"] = 15728673,
        ["vbPatInvert"] = 5898313,
        ["vbPatPaint"] = 16452105,
        ["vbPicTypeBitmap"] = 1,
        ["vbPicTypeEMetafile"] = 4,
        ["vbPicTypeIcon"] = 3,
        ["vbPicTypeMetafile"] = 2,
        ["vbPicTypeNone"] = 0,
        ["vbPixels"] = 3,
        ["vbPoints"] = 2,
        ["vbPopupMenuCenterAlign"] = 4,
        ["vbPopupMenuLeftAlign"] = 0,
        ["vbPopupMenuLeftButton"] = 0,
        ["vbPopupMenuRightAlign"] = 8,
        ["vbPopupMenuRightButton"] = 2,
        ["vbRSTypeDynaset"] = 1,
        ["vbRSTypeSnapShot"] = 2,
        ["vbRSTypeTable"] = 0,
        ["vbRed"] = 255,
        ["vbResBitmap"] = 0,
        ["vbResCursor"] = 2,
        ["vbResIcon"] = 1,
        ["vbRightButton"] = 2,
        ["vbRightJustify"] = 1,
        ["vbSBNone"] = 0,
        ["vbSModeAutomation"] = 1,
        ["vbSModeStandalone"] = 0,
        ["vbScrollBars"] = -2147483648,
        ["vbSendToBack"] = 1,
        ["vbServer"] = 1,
        ["vbShapeCircle"] = 3,
        ["vbShapeOval"] = 2,
        ["vbShapeRectangle"] = 0,
        ["vbShapeRoundedRectangle"] = 4,
        ["vbShapeRoundedSquare"] = 5,
        ["vbShapeSquare"] = 1,
        ["vbShiftMask"] = 1,
        ["vbSizable"] = 2,
        ["vbSizableToolWindow"] = 5,
        ["vbSizeAll"] = 15,
        ["vbSizeNESW"] = 6,
        ["vbSizeNS"] = 7,
        ["vbSizeNWSE"] = 8,
        ["vbSizePointer"] = 5,
        ["vbSizeWE"] = 9,
        ["vbSolid"] = 0,
        ["vbSrcAnd"] = 8913094,
        ["vbSrcCopy"] = 13369376,
        ["vbSrcErase"] = 4457256,
        ["vbSrcInvert"] = 6684742,
        ["vbSrcPaint"] = 15597702,
        ["vbStartUpManual"] = 0,
        ["vbStartUpOwner"] = 1,
        ["vbStartUpScreen"] = 2,
        ["vbStartUpWindowsDefault"] = 3,
        ["vbTileHorizontal"] = 1,
        ["vbTileVertical"] = 2,
        ["vbTitleBarText"] = -2147483639,
        ["vbTooManyLinks"] = 7,
        ["vbTransparent"] = 0,
        ["vbTwips"] = 1,
        ["vbUnchecked"] = 0,
        ["vbUpArrow"] = 10,
        ["vbUpwardDiagonal"] = 4,
        ["vbUseDefaultCursor"] = 0,
        ["vbUseODBCCursor"] = 1,
        ["vbUseServersideCursor"] = 2,
        ["vbUser"] = 0,
        ["vbVCurrency"] = 6,
        ["vbVDate"] = 7,
        ["vbVDouble"] = 5,
        ["vbVEmpty"] = 0,
        ["vbVInteger"] = 2,
        ["vbVLong"] = 3,
        ["vbVNull"] = 1,
        ["vbVSingle"] = 4,
        ["vbVString"] = 8,
        ["vbVertical"] = 2,
        ["vbVerticalLine"] = 3,
        ["vbWhite"] = 16777215,
        ["vbWhiteness"] = 16,
        ["vbWindowBackground"] = -2147483643,
        ["vbWindowFrame"] = -2147483642,
        ["vbWindowText"] = -2147483640,
        ["vbWrongFormat"] = 1,
        ["vbXorPen"] = 7,
        ["vbYellow"] = 65535,
        ["VbGet"] = 2,
        ["VbLet"] = 4,
        ["VbMethod"] = 1,
        ["VbSet"] = 8,
        ["vbAbort"] = 3,
        ["vbAbortRetryIgnore"] = 2,
        ["vbAlias"] = 64,
        ["vbApplicationModal"] = 0,
        ["vbArchive"] = 32,
        ["vbArray"] = 8192,
        ["vbBinaryCompare"] = 0,
        ["vbBoolean"] = 11,
        ["vbByte"] = 17,
        ["vbCalGreg"] = 0,
        ["vbCalHijri"] = 1,
        ["vbCancel"] = 2,
        ["vbCritical"] = 16,
        ["vbCurrency"] = 6,
        ["vbDataObject"] = 13,
        ["vbDatabaseCompare"] = 2,
        ["vbDate"] = 7,
        ["vbDecimal"] = 14,
        ["vbDefaultButton1"] = 0,
        ["vbDefaultButton2"] = 256,
        ["vbDefaultButton3"] = 512,
        ["vbDefaultButton4"] = 768,
        ["vbDirectory"] = 16,
        ["vbDouble"] = 5,
        ["vbEmpty"] = 0,
        ["vbError"] = 10,
        ["vbExclamation"] = 48,
        ["vbFalse"] = 0,
        ["vbFirstFourDays"] = 2,
        ["vbFirstFullWeek"] = 3,
        ["vbFirstJan1"] = 1,
        ["vbFriday"] = 6,
        ["vbFromUnicode"] = 128,
        ["vbGeneralDate"] = 0,
        ["vbHidden"] = 2,
        ["vbHide"] = 0,
        ["vbHiragana"] = 32,
        ["vbIMEAlphaDbl"] = 7,
        ["vbIMEAlphaSng"] = 8,
        ["vbIMEDisable"] = 3,
        ["vbIMEHiragana"] = 4,
        ["vbIMEKatakanaDbl"] = 5,
        ["vbIMEKatakanaSng"] = 6,
        ["vbIMEModeAlpha"] = 8,
        ["vbIMEModeAlphaFull"] = 7,
        ["vbIMEModeDisable"] = 3,
        ["vbIMEModeHangul"] = 10,
        ["vbIMEModeHangulFull"] = 9,
        ["vbIMEModeHiragana"] = 4,
        ["vbIMEModeKatakana"] = 5,
        ["vbIMEModeKatakanaHalf"] = 6,
        ["vbIMEModeNoControl"] = 0,
        ["vbIMEModeOff"] = 2,
        ["vbIMEModeOn"] = 1,
        ["vbIMENoOp"] = 0,
        ["vbIMEOff"] = 2,
        ["vbIMEOn"] = 1,
        ["vbIgnore"] = 5,
        ["vbInformation"] = 64,
        ["vbInteger"] = 2,
        ["vbKatakana"] = 16,
        ["vbLong"] = 3,
        ["vbLongDate"] = 1,
        ["vbLongTime"] = 3,
        ["vbLowerCase"] = 2,
        ["vbMaximizedFocus"] = 3,
        ["vbMinimizedFocus"] = 2,
        ["vbMinimizedNoFocus"] = 6,
        ["vbMonday"] = 2,
        ["vbMsgBoxHelpButton"] = 16384,
        ["vbMsgBoxRight"] = 524288,
        ["vbMsgBoxRtlReading"] = 1048576,
        ["vbMsgBoxSetForeground"] = 65536,
        ["vbNarrow"] = 8,
        ["vbNo"] = 7,
        ["vbNormal"] = 0,
        ["vbNormalFocus"] = 1,
        ["vbNormalNoFocus"] = 4,
        ["vbNull"] = 1,
        ["vbOK"] = 1,
        ["vbOKCancel"] = 1,
        ["vbOKOnly"] = 0,
        ["vbObject"] = 9,
        ["vbObjectError"] = -2147221504,
        ["vbProperCase"] = 3,
        ["vbQuestion"] = 32,
        ["vbReadOnly"] = 1,
        ["vbRetry"] = 4,
        ["vbRetryCancel"] = 5,
        ["vbSaturday"] = 7,
        ["vbShortDate"] = 2,
        ["vbShortTime"] = 4,
        ["vbSingle"] = 4,
        ["vbString"] = 8,
        ["vbSunday"] = 1,
        ["vbSystem"] = 4,
        ["vbSystemModal"] = 4096,
        ["vbTextCompare"] = 1,
        ["vbThursday"] = 5,
        ["vbTrue"] = -1,
        ["vbTuesday"] = 3,
        ["vbUnicode"] = 64,
        ["vbUpperCase"] = 1,
        ["vbUseDefault"] = -2,
        ["vbUseSystem"] = 0,
        ["vbUseSystemDayOfWeek"] = 0,
        ["vbUserDefinedType"] = 36,
        ["vbVariant"] = 12,
        ["vbVolume"] = 8,
        ["vbWednesday"] = 4,
        ["vbWide"] = 4,
        ["vbYes"] = 6,
        ["vbYesNo"] = 4,
        ["vbYesNoCancel"] = 3,
        ["vbCrLf"] = "\r\n",
        ["vbCr"] = "\r",
        ["vbLf"] = "\n",
    };

    public VB6BuiltIns(IBasicStandardLibrary stdLib)
    {
        this.stdLib = stdLib;
    }

    // VB7 M2: one shared Random for Rnd()/Randomize. VB6's Rnd returns values
    // in [0, 1); Rnd(0) repeats the last value, Rnd(negative) reseeds.
    private static Random rndRandom = new();
    private static double lastRndValue;

    // VB7 M2 phase 3a: re-seed the shared Random used by Rnd(), for the
    // Randomize statement. A fixed seed reproduces the same sequence.
    internal static void SeedRandom(int seed)
    {
        rndRandom = new Random(seed);
    }

    // VB7 M2 phase 3a: Randomize with no argument seeds from the system
    // timer (VB6's Timer: seconds since midnight), mixed with the tick
    // count so two runs in the same millisecond still differ.
    internal static void SeedRandomFromTimer()
    {
        var timerSeed = (int)DateTime.Now.TimeOfDay.TotalMilliseconds ^ Environment.TickCount;
        rndRandom = new Random(timerSeed);
    }

    // VB7 M2: sequential file I/O state, set by BasicInterpreter. Null
    // when the interpreter was created without file support (never in
    // practice: BasicInterpreter always sets it).
    public VBFileIO? FileIO { get; set; }

    // VB7 M2: `Option Compare Text` mode, set by BasicInterpreter from the
    // PrePass. Used as the default compare argument of InStr / Replace /
    // Split when the caller omits it.
    public bool TextCompare { get; set; }

    public async Task<Vb6Value?> EvaluateBuiltInFunction(string name, List<Vb6Value> args)
    {
        name = name.ToLower();
        return name switch
        {
            "mid" => (Vb6Value?)Mid(args),
            "ucase" => UCase(args),
            "lcase" => LCase(args),
            "lbound" => LBound(args),
            "ubound" => UBound(args),
            "msgbox" => await MsgBox(args),
            "inputbox" => await InputBox(args),
            // VB7 M2 P0: string functions
            "len" => Len(args),
            "left" => Left(args),
            "right" => Right(args),
            "trim" => Trim(args),
            "ltrim" => LTrim(args),
            "rtrim" => RTrim(args),
            "instr" => InStr(args),
            "replace" => Replace(args),
            "split" => Split(args),
            "join" => Join(args),
            // VB7 M2 P0: conversion functions
            "val" => Val(args),
            "str" => Str(args),
            "cstr" => CStr(args),
            "cint" => CInt(args),
            "clng" => CLng(args),
            "cdbl" => CDbl(args),
            "cbool" => CBool(args),
            "cdate" => CDate(args),
            // VB7 M2 P0: type checks
            "isnumeric" => IsNumeric(args),
            "isdate" => IsDate(args),
            "isnull" => IsNull(args),
            "isempty" => IsEmpty(args),
            // VB7 M2 P0: math functions
            "abs" => Abs(args),
            "int" => Int(args),
            "fix" => Fix(args),
            "round" => Round(args),
            "sqr" => Sqr(args),
            "rnd" => Rnd(args),
            // VB7 M2 P0: date/time functions
            "format" => Format(args),
            "now" => Now(args),
            "date" => Date(args),
            "time" => Time(args),
            "year" => Year(args),
            "month" => Month(args),
            "day" => Day(args),
            "hour" => Hour(args),
            "minute" => Minute(args),
            "second" => Second(args),
            "dateadd" => DateAdd(args),
            "datediff" => DateDiff(args),
            // VB7 M2 P0: conditional functions
            "iif" => IIf(args),
            "choose" => Choose(args),
            "switch" => Switch(args),
            // VB7 M2: sequential file I/O functions
            "eof" => Eof(args),
            "freefile" => FreeFile(args),
            // VB7 M3 phase 2: picture / color helpers
            "loadpicture" => LoadPicture(args),
            "rgb" => Rgb(args),
            _ => (Vb6Value?)null
        };
    }

    // VB7 M3 phase 2: `LoadPicture([filename])` returns a picture object
    // in VB6. This runtime represents pictures by their file path
    // (PictureProperty is a string); no argument (or "") means no picture.
    private static Vb6Value LoadPicture(List<Vb6Value> args)
    {
        if (args.Count == 0)
            return new Vb6Value("");
        return new Vb6Value(args[0].Value?.ToString() ?? "");
    }

    // VB7 M3 phase 2: `RGB(red, green, blue)` returns the VB6 color Long
    // (&HBBGGRR).
    private static Vb6Value Rgb(List<Vb6Value> args)
    {
        if (args.Count != 3)
            throw new Exception("Error: RGB function requires three args");
        var r = Convert.ToInt32(ToDouble(args[0])) & 0xFF;
        var g = Convert.ToInt32(ToDouble(args[1])) & 0xFF;
        var b = Convert.ToInt32(ToDouble(args[2])) & 0xFF;
        return r | (g << 8) | (b << 16);
    }

    private async Task<Vb6Value> InputBox(List<Vb6Value> args)
    {
        var prompt = args.Count >= 1 ? args[0].Value?.ToString() : "";
        var caption = args.Count >= 2 ? args[1].Value?.ToString() : "";
        var defaultText = args.Count >= 3 ? args[2].Value?.ToString() : "";
        var result = await stdLib.InputBox(prompt ?? "", caption ?? "", defaultText ?? "");
        return (result ?? "");
    }

    private async Task<Vb6Value> MsgBox(List<Vb6Value> args)
    {
        var text = args.Count >= 1 ? args[0].Value?.ToString() : "";
        var style = (VBMsgBoxStyle)(args.Count >= 2 ? args[1].Value as int? ?? 0 : 0);
        var styleIcon = style & VBMsgBoxStyle.IconBits;
        var styleButtons = style & VBMsgBoxStyle.ButtonsBits;
        var icon = default(MessageBoxIcon);
        var buttons = MessageBoxButtons.Ok;
        if (styleIcon == VBMsgBoxStyle.vbCritical)
            icon = MessageBoxIcon.Error;
        else if (styleIcon == VBMsgBoxStyle.vbExclamation)
            icon = MessageBoxIcon.Warning;
        else if (styleIcon == VBMsgBoxStyle.vbQuestion)
            icon = MessageBoxIcon.Question;
        else if (styleIcon == VBMsgBoxStyle.vbInformation)
            icon = MessageBoxIcon.Information;

        if (styleButtons == VBMsgBoxStyle.vbOKOnly)
            buttons = MessageBoxButtons.Ok;
        else if (styleButtons == VBMsgBoxStyle.vbOKCancel)
            buttons = MessageBoxButtons.OkCancel;
        else if (styleButtons == VBMsgBoxStyle.vbAbortRetryIgnore)
            buttons = MessageBoxButtons.AbortRetryIgnore;
        else if (styleButtons == VBMsgBoxStyle.vbYesNoCancel)
            buttons = MessageBoxButtons.YesNoCancel;
        else if (styleButtons == VBMsgBoxStyle.vbYesNo)
            buttons = MessageBoxButtons.YesNo;
        else if (styleButtons == VBMsgBoxStyle.vbRetryCancel)
            buttons = MessageBoxButtons.RetryCancel;

        var result = await stdLib.MsgBox(text ?? "", "", buttons, icon);
        var vbResult = result switch
        {
            MessageBoxResult.None => VBMsgBoxResult.vbOK,
            MessageBoxResult.Ok => VBMsgBoxResult.vbOK,
            MessageBoxResult.Cancel => VBMsgBoxResult.vbCancel,
            MessageBoxResult.Abort => VBMsgBoxResult.vbAbort,
            MessageBoxResult.Retry => VBMsgBoxResult.vbRetry,
            MessageBoxResult.Ignore => VBMsgBoxResult.vbIgnore,
            MessageBoxResult.Yes => VBMsgBoxResult.vbYes,
            MessageBoxResult.No => VBMsgBoxResult.vbNo,
            MessageBoxResult.TryAgain => VBMsgBoxResult.vbOK,
            MessageBoxResult.Continue => VBMsgBoxResult.vbOK,
            _ => throw new ArgumentOutOfRangeException()
        };
        return (int)vbResult;
    }

    private static Vb6Value UCase(List<Vb6Value> args)
    {
        if (args.Count != 1)
            throw new Exception("Error: UCase function requires one arg (string)");
        if (args[0].IsNull)
            return Vb6Value.Null;
        if (args[0].Type != Vb6Value.ValueType.String)
            throw new Exception("Type mismatch, string expected");
        return ((string)args[0].Value!).ToUpper();
    }

    private static Vb6Value LCase(List<Vb6Value> args)
    {
        if (args.Count != 1)
            throw new Exception("Error: LCase function requires one arg (string)");
        if (args[0].IsNull)
            return Vb6Value.Null;
        if (args[0].Type != Vb6Value.ValueType.String)
            throw new Exception("Type mismatch, string expected");
        return ((string)args[0].Value!).ToLower();
    }

    private static Vb6Value LBound(List<Vb6Value> args)
    {
        if (args.Count < 1 || args.Count > 2)
            throw new Exception("Error: LBound takes one or two args");
        if (args[0].Value is not VBArray array)
            throw new Exception("Error: Array expected");
        int dimension = args.Count >= 2 ? (int)args[1].Value! : 1;
        return new Vb6Value(array.LowerBound(dimension));
    }

    private static Vb6Value UBound(List<Vb6Value> args)
    {
        if (args.Count < 1 || args.Count > 2)
            throw new Exception("Error: LBound takes one or two args");
        if (args[0].Value is not VBArray array)
            throw new Exception("Error: Array expected");
        int dimension = args.Count >= 2 ? (int)args[1].Value! : 1;
        return new Vb6Value(array.UpperBound(dimension));
    }

    private static Vb6Value Mid(List<Vb6Value> args)
    {
        if (args.Count < 2)
            throw new Exception("Error: MID function requires at least two args (string, int)");
        if (args[0].IsNull)
            return Vb6Value.Null;
        if (args[0].Type != Vb6Value.ValueType.String)
            throw new Exception("Type mismatch, string expected");
        if (args[1].Type != Vb6Value.ValueType.Integer)
            throw new Exception("Type mismatch, int expected");
        if (args.Count >= 3 && args[2].Type != Vb6Value.ValueType.Integer)
            throw new Exception("Type mismatch, int expected");

        var str = (string)args[0].Value!;
        var start = (int)args[1].Value!;

        if (start <= 0)
            throw new Exception("Invalid procedure call or argument (start <= 0)");

        var length = args.Count >= 3 ? (int)args[2].Value! : str.Length;

        if (start >= str.Length)
            return new Vb6Value("");

        length = Math.Min(length, str.Length + 1 - start);

        return new Vb6Value(str.Substring(start - 1, length));
    }

    // ---- VB7 M2: coercion helpers (VB6 rules, invariant culture) ----

    private static void RequireArgs(List<Vb6Value> args, int min, int max, string name)
    {
        if (args.Count < min || args.Count > max)
            throw new Exception($"Error: {name} requires {(min == max ? min.ToString(CultureInfo.InvariantCulture) : min + " to " + max)} argument(s)");
    }

    private static bool AnyNull(List<Vb6Value> args)
    {
        foreach (var a in args)
            if (a.IsNull)
                return true;
        return false;
    }

    private static bool IsNumericType(Vb6Value v)
        => v.Type == Vb6Value.ValueType.Integer || v.Type == Vb6Value.ValueType.Single || v.Type == Vb6Value.ValueType.Double;

    /// <summary>VB6 numeric parsing: plain numbers, "&amp;H" hex and "&amp;O" octal.</summary>
    private static bool TryParseNumber(string text, out double result)
    {
        result = 0;
        text = text.Trim();
        if (text.Length == 0)
            return false;
        if (text.StartsWith("&H", StringComparison.OrdinalIgnoreCase))
        {
            var hex = text.Substring(2).TrimEnd('&');
            if (hex.Length == 0 || !hex.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F')))
                return false;
            result = Convert.ToInt64(hex, 16);
            return true;
        }
        if (text.StartsWith("&O", StringComparison.OrdinalIgnoreCase))
        {
            var oct = text.Substring(2).TrimEnd('&');
            if (oct.Length == 0 || !oct.All(c => c >= '0' && c <= '7'))
                return false;
            result = Convert.ToInt64(oct, 8);
            return true;
        }
        return double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out result);
    }

    private static double ToDouble(Vb6Value v)
    {
        if (v.IsNull)
            throw new Exception("Invalid use of Null");
        if (v.Type == Vb6Value.ValueType.Integer) return (int)v.Value!;
        if (v.Type == Vb6Value.ValueType.Single) return (float)v.Value!;
        if (v.Type == Vb6Value.ValueType.Double) return (double)v.Value!;
        if (v.Type == Vb6Value.ValueType.Boolean) return (bool)v.Value! ? -1 : 0;
        if (v.Type == Vb6Value.ValueType.String)
        {
            if (TryParseNumber((string)v.Value!, out var d)) return d;
            throw new Exception("Type mismatch");
        }
        if (v.Type == Vb6Value.ValueType.Date) return ((DateTime)v.Value!).ToOADate();
        if (v.Type == Vb6Value.ValueType.EmptyVariant) return 0;
        throw new Exception("Type mismatch");
    }

    /// <summary>VB6 string conversion: numbers without a leading space (unlike Str), True/False for Booleans.</summary>
    private static string ToStringVb(Vb6Value v)
    {
        if (v.IsNull)
            throw new Exception("Invalid use of Null");
        if (v.Type == Vb6Value.ValueType.String) return (string)v.Value!;
        if (v.Type == Vb6Value.ValueType.Integer) return ((int)v.Value!).ToString(CultureInfo.InvariantCulture);
        if (v.Type == Vb6Value.ValueType.Single) return ((float)v.Value!).ToString(CultureInfo.InvariantCulture);
        if (v.Type == Vb6Value.ValueType.Double) return FormatDouble((double)v.Value!);
        if (v.Type == Vb6Value.ValueType.Boolean) return (bool)v.Value! ? "True" : "False";
        if (v.Type == Vb6Value.ValueType.Date) return ((DateTime)v.Value!).ToString(CultureInfo.InvariantCulture);
        if (v.Type == Vb6Value.ValueType.EmptyVariant) return "";
        throw new Exception("Type mismatch");
    }

    private static string FormatDouble(double d)
        => d.ToString("G", CultureInfo.InvariantCulture);

    private static bool ToBool(Vb6Value v)
    {
        if (v.IsNull)
            throw new Exception("Invalid use of Null");
        if (v.Type == Vb6Value.ValueType.Boolean) return (bool)v.Value!;
        if (v.Type == Vb6Value.ValueType.String)
        {
            var s = ((string)v.Value!).Trim();
            if (string.Equals(s, "True", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "False", StringComparison.OrdinalIgnoreCase)) return false;
            if (TryParseNumber(s, out var d)) return d != 0;
            throw new Exception("Type mismatch");
        }
        if (v.Type == Vb6Value.ValueType.EmptyVariant) return false;
        return ToDouble(v) != 0;
    }

    private static DateTime ToDateTime(Vb6Value v)
    {
        if (v.IsNull)
            throw new Exception("Invalid use of Null");
        if (v.Type == Vb6Value.ValueType.Date) return (DateTime)v.Value!;
        if (v.Type == Vb6Value.ValueType.String)
        {
            if (DateTime.TryParse((string)v.Value!, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) return dt;
            throw new Exception("Type mismatch");
        }
        if (IsNumericType(v) || v.Type == Vb6Value.ValueType.Boolean)
            return DateTime.FromOADate(ToDouble(v));
        if (v.Type == Vb6Value.ValueType.EmptyVariant) return new DateTime(1899, 12, 30);
        throw new Exception("Type mismatch");
    }

    // ---- VB7 M2 P0: string functions ----

    private static Vb6Value Len(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Len");
        if (args[0].IsNull) return Vb6Value.Null;
        // VB6 Len returns the number of bytes needed to store a value:
        // characters for strings, storage size for scalars.
        if (args[0].Type == Vb6Value.ValueType.String) return ((string)args[0].Value!).Length;
        if (args[0].Type == Vb6Value.ValueType.Integer) return 2;
        if (args[0].Type == Vb6Value.ValueType.Single) return 4;
        if (args[0].Type == Vb6Value.ValueType.Double) return 8;
        if (args[0].Type == Vb6Value.ValueType.Boolean) return 2;
        if (args[0].Type == Vb6Value.ValueType.Date) return 8;
        if (args[0].Type == Vb6Value.ValueType.EmptyVariant) return 0;
        throw new Exception("Type mismatch");
    }

    private static Vb6Value Left(List<Vb6Value> args)
    {
        RequireArgs(args, 2, 2, "Left");
        if (AnyNull(args)) return Vb6Value.Null;
        var s = ToStringVb(args[0]);
        var n = Convert.ToInt32(ToDouble(args[1]));
        if (n <= 0) return "";
        return s.Substring(0, Math.Min(n, s.Length));
    }

    private static Vb6Value Right(List<Vb6Value> args)
    {
        RequireArgs(args, 2, 2, "Right");
        if (AnyNull(args)) return Vb6Value.Null;
        var s = ToStringVb(args[0]);
        var n = Convert.ToInt32(ToDouble(args[1]));
        if (n <= 0) return "";
        if (n >= s.Length) return s;
        return s.Substring(s.Length - n);
    }

    private static Vb6Value Trim(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Trim");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToStringVb(args[0]).Trim(' ');
    }

    private static Vb6Value LTrim(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "LTrim");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToStringVb(args[0]).TrimStart(' ');
    }

    private static Vb6Value RTrim(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "RTrim");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToStringVb(args[0]).TrimEnd(' ');
    }

    private Vb6Value InStr(List<Vb6Value> args)
    {
        RequireArgs(args, 2, 4, "InStr");
        if (AnyNull(args)) return Vb6Value.Null;
        int start = 1;
        string string1, string2;
        // VB7 M2: omitted compare defaults to the module's Option Compare.
        int compare = TextCompare ? 1 : 0;
        if (args.Count == 2)
        {
            string1 = ToStringVb(args[0]);
            string2 = ToStringVb(args[1]);
        }
        else if (args.Count == 3 && args[0].Type == Vb6Value.ValueType.String)
        {
            // InStr(string1, string2, compare)
            string1 = ToStringVb(args[0]);
            string2 = ToStringVb(args[1]);
            compare = Convert.ToInt32(ToDouble(args[2]));
        }
        else if (args.Count == 3)
        {
            start = Convert.ToInt32(ToDouble(args[0]));
            string1 = ToStringVb(args[1]);
            string2 = ToStringVb(args[2]);
        }
        else
        {
            start = Convert.ToInt32(ToDouble(args[0]));
            string1 = ToStringVb(args[1]);
            string2 = ToStringVb(args[2]);
            compare = Convert.ToInt32(ToDouble(args[3]));
        }
        if (start < 1 || (compare != 0 && compare != 1))
            throw new Exception("Invalid procedure call or argument");
        if (string2.Length == 0) return start;
        if (start > string1.Length) return 0;
        var comparison = compare == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var index = string1.IndexOf(string2, start - 1, comparison);
        return index < 0 ? 0 : index + 1;
    }

    private Vb6Value Replace(List<Vb6Value> args)
    {
        RequireArgs(args, 3, 6, "Replace");
        if (AnyNull(args)) return Vb6Value.Null;
        var expression = ToStringVb(args[0]);
        var find = ToStringVb(args[1]);
        var replacement = ToStringVb(args[2]);
        var start = args.Count >= 4 ? Convert.ToInt32(ToDouble(args[3])) : 1;
        var count = args.Count >= 5 ? Convert.ToInt32(ToDouble(args[4])) : -1;
        var compare = args.Count >= 6 ? Convert.ToInt32(ToDouble(args[5])) : (TextCompare ? 1 : 0);
        if (start < 1 || (compare != 0 && compare != 1))
            throw new Exception("Invalid procedure call or argument");
        if (find.Length == 0) return expression;
        var comparison = compare == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var head = start > 1 ? expression.Substring(0, Math.Min(start - 1, expression.Length)) : "";
        var tail = start > 1 ? expression.Substring(Math.Min(start - 1, expression.Length)) : expression;
        var result = new StringBuilder();
        var remaining = tail;
        var replaced = 0;
        while (count < 0 || replaced < count)
        {
            var idx = remaining.IndexOf(find, comparison);
            if (idx < 0) break;
            result.Append(remaining, 0, idx).Append(replacement);
            remaining = remaining.Substring(idx + find.Length);
            replaced++;
        }
        result.Append(remaining);
        return head + result.ToString();
    }

    private Vb6Value Split(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 4, "Split");
        if (args[0].IsNull) return Vb6Value.Null;
        var expression = ToStringVb(args[0]);
        var delimiter = args.Count >= 2 ? ToStringVb(args[1]) : " ";
        var limit = args.Count >= 3 ? Convert.ToInt32(ToDouble(args[2])) : -1;
        var compare = args.Count >= 4 ? Convert.ToInt32(ToDouble(args[3])) : (TextCompare ? 1 : 0);
        if (compare != 0 && compare != 1)
            throw new Exception("Invalid procedure call or argument");
        string[] parts;
        if (limit == 0)
        {
            parts = Array.Empty<string>();
        }
        else if (delimiter.Length == 0)
        {
            parts = new string[expression.Length];
            for (var i = 0; i < expression.Length; i++)
                parts[i] = expression[i].ToString();
        }
        else
        {
            var comparison = compare == 1 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var list = new List<string>();
            var rest = expression;
            while (limit < 0 || list.Count < limit - 1)
            {
                var idx = rest.IndexOf(delimiter, comparison);
                if (idx < 0) break;
                list.Add(rest.Substring(0, idx));
                rest = rest.Substring(idx + delimiter.Length);
            }
            list.Add(rest);
            parts = list.ToArray();
        }
        var arrayType = new Vb6Value.ValueType(Vb6Value.ValueType.String, true);
        var value = new Vb6Value(arrayType, new List<(int, int)> { (0, parts.Length - 1) });
        var array = (VBArray)value.Value!;
        for (var i = 0; i < parts.Length; i++)
            array.SetValue(new[] { i }, new Vb6Value(parts[i]));
        return value;
    }

    private static Vb6Value Join(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 2, "Join");
        if (args[0].IsNull) return Vb6Value.Null;
        if (args[0].Value is not VBArray array)
            throw new Exception("Type mismatch, array expected");
        var delimiter = args.Count >= 2 ? ToStringVb(args[1]) : " ";
        var parts = new List<string>();
        for (var i = array.LowerBound(); i <= array.UpperBound(); i++)
        {
            var element = array.GetValue(new[] { i });
            if (element.IsNull)
                throw new Exception("Invalid use of Null");
            parts.Add(ToStringVb(element));
        }
        return string.Join(delimiter, parts);
    }

    // ---- VB7 M2 P0: conversion functions ----

    /// <summary>VB6 Val: parses the leading number of a string, 0 if none.</summary>
    private static Vb6Value Val(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Val");
        if (args[0].IsNull) return Vb6Value.Null;
        return new Vb6Value(ParseLeadingNumber(ToStringVb(args[0])));
    }

    private static double ParseLeadingNumber(string text)
    {
        var i = 0;
        while (i < text.Length && (text[i] == ' ' || text[i] == '\t')) i++;
        if (i >= text.Length) return 0;
        var sign = 1.0;
        if (text[i] == '+' || text[i] == '-')
        {
            if (text[i] == '-') sign = -1;
            i++;
        }
        if (i + 1 < text.Length && text[i] == '&' && (text[i + 1] == 'H' || text[i + 1] == 'h'))
        {
            var hex = "";
            i += 2;
            while (i < text.Length && ((text[i] >= '0' && text[i] <= '9') || (text[i] >= 'a' && text[i] <= 'f') || (text[i] >= 'A' && text[i] <= 'F')))
            {
                hex += text[i];
                i++;
            }
            if (hex.Length == 0) return 0;
            return sign * Convert.ToInt64(hex, 16);
        }
        if (i + 1 < text.Length && text[i] == '&' && (text[i + 1] == 'O' || text[i + 1] == 'o'))
        {
            var oct = "";
            i += 2;
            while (i < text.Length && text[i] >= '0' && text[i] <= '7')
            {
                oct += text[i];
                i++;
            }
            if (oct.Length == 0) return 0;
            return sign * Convert.ToInt64(oct, 8);
        }
        var start = i;
        var hasDigits = false;
        while (i < text.Length && char.IsDigit(text[i])) { i++; hasDigits = true; }
        if (i < text.Length && text[i] == '.')
        {
            i++;
            while (i < text.Length && char.IsDigit(text[i])) { i++; hasDigits = true; }
        }
        if (!hasDigits) return 0;
        if (i < text.Length && (text[i] == 'e' || text[i] == 'E'))
        {
            var j = i + 1;
            if (j < text.Length && (text[j] == '+' || text[j] == '-')) j++;
            var k = j;
            while (k < text.Length && char.IsDigit(text[k])) k++;
            if (k > j) i = k;
        }
        var numberText = text.Substring(start, i - start);
        if (double.TryParse(numberText, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return sign * d;
        return 0;
    }

    /// <summary>VB6 Str: a leading space for non-negative numbers, "-" for negative ones.</summary>
    private static Vb6Value Str(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Str");
        if (args[0].IsNull) return Vb6Value.Null;
        var d = ToDouble(args[0]);
        return d < 0 ? "-" + FormatDouble(-d) : " " + FormatDouble(d);
    }

    private static Vb6Value CStr(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "CStr");
        return ToStringVb(args[0]);
    }

    /// <summary>VB6 CInt uses banker's rounding (half to even), like Convert.ToInt32.</summary>
    private static Vb6Value CInt(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "CInt");
        return Convert.ToInt32(ToDouble(args[0]));
    }

    /// <summary>VB6 CLng. Note: this interpreter stores Long as a 32-bit Integer,
    /// so values outside the Int32 range raise an overflow error.</summary>
    private static Vb6Value CLng(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "CLng");
        var l = Convert.ToInt64(ToDouble(args[0]));
        if (l > int.MaxValue || l < int.MinValue)
            throw new Exception("Overflow");
        return (int)l;
    }

    private static Vb6Value CDbl(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "CDbl");
        return new Vb6Value(ToDouble(args[0]));
    }

    private static Vb6Value CBool(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "CBool");
        return new Vb6Value(ToBool(args[0]));
    }

    private static Vb6Value CDate(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "CDate");
        return new Vb6Value(ToDateTime(args[0]));
    }

    // ---- VB7 M2 P0: type checks ----

    private static Vb6Value IsNumeric(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "IsNumeric");
        var v = args[0];
        if (v.IsNull || v.Type == Vb6Value.ValueType.EmptyVariant) return false;
        if (IsNumericType(v)) return true;
        if (v.Type == Vb6Value.ValueType.String)
        {
            var s = ((string)v.Value!).Trim();
            if (s.Length == 0) return false;
            return TryParseNumber(s, out _);
        }
        return false;
    }

    private static Vb6Value IsDate(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "IsDate");
        var v = args[0];
        if (v.IsNull || v.Type == Vb6Value.ValueType.EmptyVariant) return false;
        if (v.Type == Vb6Value.ValueType.Date) return true;
        if (v.Type == Vb6Value.ValueType.String)
            return DateTime.TryParse((string)v.Value!, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
        if (IsNumericType(v)) return true;
        return false;
    }

    private static Vb6Value IsNull(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "IsNull");
        return args[0].IsNull;
    }

    private static Vb6Value IsEmpty(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "IsEmpty");
        return args[0].Type == Vb6Value.ValueType.EmptyVariant;
    }

    // ---- VB7 M2 P0: math functions ----

    private static Vb6Value Abs(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Abs");
        if (args[0].IsNull) return Vb6Value.Null;
        if (args[0].Type == Vb6Value.ValueType.Integer) return Math.Abs((int)args[0].Value!);
        if (args[0].Type == Vb6Value.ValueType.Single) return new Vb6Value(Math.Abs((float)args[0].Value!));
        return new Vb6Value(Math.Abs(ToDouble(args[0])));
    }

    /// <summary>VB6 Int: the largest integer less than or equal to the number.</summary>
    private static Vb6Value Int(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Int");
        if (args[0].IsNull) return Vb6Value.Null;
        if (args[0].Type == Vb6Value.ValueType.Integer) return args[0];
        return new Vb6Value(Math.Floor(ToDouble(args[0])));
    }

    /// <summary>VB6 Fix: the integer part, truncated toward zero.</summary>
    private static Vb6Value Fix(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Fix");
        if (args[0].IsNull) return Vb6Value.Null;
        if (args[0].Type == Vb6Value.ValueType.Integer) return args[0];
        return new Vb6Value(Math.Truncate(ToDouble(args[0])));
    }

    /// <summary>VB6 Round uses banker's rounding (half to even).</summary>
    private static Vb6Value Round(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 2, "Round");
        if (AnyNull(args)) return Vb6Value.Null;
        var digits = args.Count >= 2 ? Convert.ToInt32(ToDouble(args[1])) : 0;
        if (digits < 0 || digits > 16)
            throw new Exception("Invalid procedure call or argument");
        return new Vb6Value(Math.Round(ToDouble(args[0]), digits, MidpointRounding.ToEven));
    }

    private static Vb6Value Sqr(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Sqr");
        if (args[0].IsNull) return Vb6Value.Null;
        var d = ToDouble(args[0]);
        if (d < 0)
            throw new Exception("Invalid procedure call or argument");
        return new Vb6Value(Math.Sqrt(d));
    }

    private static Vb6Value Rnd(List<Vb6Value> args)
    {
        RequireArgs(args, 0, 1, "Rnd");
        if (args.Count == 1 && !args[0].IsNull)
        {
            var seed = ToDouble(args[0]);
            if (seed < 0)
                rndRandom = new Random((int)seed);
            else if (seed == 0)
                return new Vb6Value(lastRndValue);
        }
        lastRndValue = rndRandom.NextDouble();
        return new Vb6Value(lastRndValue);
    }

    // ---- VB7 M2 P0: date/time functions (subset of VB6 Format; see below) ----

    private static Vb6Value Now(List<Vb6Value> args)
    {
        RequireArgs(args, 0, 0, "Now");
        return new Vb6Value(DateTime.Now);
    }

    private static Vb6Value Date(List<Vb6Value> args)
    {
        RequireArgs(args, 0, 0, "Date");
        return new Vb6Value(DateTime.Today);
    }

    private static Vb6Value Time(List<Vb6Value> args)
    {
        RequireArgs(args, 0, 0, "Time");
        return new Vb6Value(DateTime.Now);
    }

    private static Vb6Value Year(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Year");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToDateTime(args[0]).Year;
    }

    private static Vb6Value Month(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Month");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToDateTime(args[0]).Month;
    }

    private static Vb6Value Day(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Day");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToDateTime(args[0]).Day;
    }

    private static Vb6Value Hour(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Hour");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToDateTime(args[0]).Hour;
    }

    private static Vb6Value Minute(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Minute");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToDateTime(args[0]).Minute;
    }

    private static Vb6Value Second(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "Second");
        if (args[0].IsNull) return Vb6Value.Null;
        return ToDateTime(args[0]).Second;
    }

    private static Vb6Value DateAdd(List<Vb6Value> args)
    {
        RequireArgs(args, 3, 3, "DateAdd");
        if (AnyNull(args)) return Vb6Value.Null;
        var interval = ToStringVb(args[0]).ToLowerInvariant();
        var number = ToDouble(args[1]);
        var date = ToDateTime(args[2]);
        var result = interval switch
        {
            "yyyy" => date.AddYears((int)number),
            "q" => date.AddMonths((int)number * 3),
            "m" => date.AddMonths((int)number),
            "y" or "d" or "w" => date.AddDays(number),
            "ww" => date.AddDays(number * 7),
            "h" => date.AddHours(number),
            "n" => date.AddMinutes(number),
            "s" => date.AddSeconds(number),
            _ => throw new Exception("Invalid procedure call or argument")
        };
        return new Vb6Value(result);
    }

    private static Vb6Value DateDiff(List<Vb6Value> args)
    {
        RequireArgs(args, 3, 5, "DateDiff");
        if (AnyNull(args)) return Vb6Value.Null;
        var interval = ToStringVb(args[0]).ToLowerInvariant();
        var d1 = ToDateTime(args[1]);
        var d2 = ToDateTime(args[2]);
        var span = d2 - d1;
        // Day-based intervals count calendar days, not elapsed time.
        var calendarDays = (d2.Date - d1.Date).Days;
        var result = interval switch
        {
            "yyyy" => d2.Year - d1.Year,
            "q" => (d2.Year - d1.Year) * 4 + (d2.Month - 1) / 3 - (d1.Month - 1) / 3,
            "m" => (d2.Year - d1.Year) * 12 + d2.Month - d1.Month,
            "y" or "d" => calendarDays,
            // "w"/"ww" are whole weeks here; VB6's calendar-week counting
            // (first day of week) is not implemented yet.
            "w" or "ww" => calendarDays / 7,
            "h" => (int)Math.Truncate(span.TotalHours),
            "n" => (int)Math.Truncate(span.TotalMinutes),
            "s" => (int)Math.Truncate(span.TotalSeconds),
            _ => throw new Exception("Invalid procedure call or argument")
        };
        return result;
    }

    /// <summary>
    /// VB6 Format, subset: .NET-compatible custom formats ("0.00", "#,##0.00",
    /// "yyyy-MM-dd", ...) plus the named formats below. Full VB6 format
    /// strings (e.g. "@", "&amp;", literal text quoting) are not supported yet.
    /// </summary>
    private static Vb6Value Format(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 2, "Format");
        if (args[0].IsNull) return Vb6Value.Null;
        if (args.Count == 1) return ToStringVb(args[0]);
        var format = ToStringVb(args[1]);
        if (format.Length == 0) return ToStringVb(args[0]);
        if (args[0].Type == Vb6Value.ValueType.Date)
        {
            var dt = (DateTime)args[0].Value!;
            return format switch
            {
                "General Date" => dt.ToString("G", CultureInfo.InvariantCulture),
                "Long Date" => dt.ToString("D", CultureInfo.InvariantCulture),
                "Short Date" => dt.ToString("d", CultureInfo.InvariantCulture),
                "Long Time" => dt.ToString("T", CultureInfo.InvariantCulture),
                "Short Time" => dt.ToString("t", CultureInfo.InvariantCulture),
                _ => dt.ToString(format, CultureInfo.InvariantCulture)
            };
        }
        if (IsNumericType(args[0]) || args[0].Type == Vb6Value.ValueType.Boolean)
        {
            var d = ToDouble(args[0]);
            return format switch
            {
                "Currency" => d.ToString("C", CultureInfo.InvariantCulture),
                "Percent" => d.ToString("P", CultureInfo.InvariantCulture),
                "Yes/No" => d != 0 ? "Yes" : "No",
                "True/False" => d != 0 ? "True" : "False",
                "On/Off" => d != 0 ? "On" : "Off",
                _ => d.ToString(format, CultureInfo.InvariantCulture)
            };
        }
        return ToStringVb(args[0]);
    }

    // ---- VB7 M2 P0: conditional functions ----

    private static Vb6Value IIf(List<Vb6Value> args)
    {
        RequireArgs(args, 3, 3, "IIf");
        return ToBool(args[0]) ? args[1] : args[2];
    }

    private static Vb6Value Choose(List<Vb6Value> args)
    {
        if (args.Count < 2)
            throw new Exception("Error: Choose requires at least two arguments");
        if (args[0].IsNull) return Vb6Value.Null;
        var index = Convert.ToInt32(ToDouble(args[0]));
        if (index < 1 || index > args.Count - 1) return Vb6Value.Null;
        return args[index];
    }

    private static Vb6Value Switch(List<Vb6Value> args)
    {
        if (args.Count % 2 != 0)
            throw new Exception("Error: Switch requires an even number of arguments");
        for (var i = 0; i < args.Count; i += 2)
        {
            if (args[i].IsNull) continue;
            if (ToBool(args[i])) return args[i + 1];
        }
        return Vb6Value.Null;
    }

    // VB7 M2: sequential file I/O functions. EOF(n) reports whether an
    // Input-mode file is at end of file; FreeFile returns the lowest unused
    // file number (1-255).
    private Vb6Value Eof(List<Vb6Value> args)
    {
        RequireArgs(args, 1, 1, "EOF");
        if (FileIO == null)
            throw new Exception("File I/O is not available");
        var fileNumber = Convert.ToInt32(ToDouble(args[0]));
        return new Vb6Value(FileIO.Eof(fileNumber));
    }

    private Vb6Value FreeFile(List<Vb6Value> args)
    {
        RequireArgs(args, 0, 0, "FreeFile");
        if (FileIO == null)
            throw new Exception("File I/O is not available");
        return new Vb6Value(FileIO.FreeFile());
    }

    public bool TryGetBuiltInConstant(string name, out Vb6Value constant)
    {
        return builtInConstants.TryGetValue(name, out constant);
    }
}