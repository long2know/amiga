"""Annotate Ghidra pseudo-C for the Amiga Colonization executable.

Renames the AmigaOS library-base globals (identified from the OpenLibrary calls in hunk00/hunk02)
and appends the library function name to every `(**(code **)(<base> + -0xNN))(` call.
Bases copied into locals (`iVar1 = DAT_00082868;`) are tracked per function.

usage: python3 annotate_amiga_calls.py <decompiled dir>   (edits *.c in place, idempotent)
"""
import re, sys, pathlib

BASES = {
    '_DAT_00000004': ('ExecBase', 'exec'),
    'DAT_000792ec': ('ExecLibBase', 'exec'),
    'DAT_000792c8': ('DOSBase', 'dos'),
    'DAT_00082868': ('GfxBase', 'graphics'),
    'DAT_0008286c': ('GfxBase2', 'graphics'),
    'DAT_000792f0': ('IntuitionBase', 'intuition'),
    'DAT_00082860': ('DiskfontBase', 'diskfont'),
    'DAT_00082864': ('DiskfontBase2', 'diskfont'),
}

def table(names, start=30):
    return {start + 6 * i: n for i, n in enumerate(names) if n}

LVO = {
    'exec': {**table(['Supervisor', 'ExitIntr', 'Schedule', 'Reschedule', 'Switch', 'Dispatch', 'Exception', 'InitCode',
                      'InitStruct', 'MakeLibrary', 'MakeFunctions', 'FindResident', 'InitResident', 'Alert', 'Debug',
                      'Disable', 'Enable', 'Forbid', 'Permit', 'SetSR', 'SuperState', 'UserState', 'SetIntVector',
                      'AddIntServer', 'RemIntServer', 'Cause', 'Allocate', 'Deallocate', 'AllocMem', 'AllocAbs',
                      'FreeMem', 'AvailMem', 'AllocEntry', 'FreeEntry', 'Insert', 'AddHead', 'AddTail', 'Remove',
                      'RemHead', 'RemTail', 'Enqueue', 'FindName', 'AddTask', 'RemTask', 'FindTask', 'SetTaskPri',
                      'SetSignal', 'SetExcept', 'Wait', 'Signal', 'AllocSignal', 'FreeSignal', 'AllocTrap',
                      'FreeTrap', 'AddPort', 'RemPort', 'PutMsg', 'GetMsg', 'ReplyMsg', 'WaitPort', 'FindPort',
                      'AddLibrary', 'RemLibrary', 'OldOpenLibrary', 'CloseLibrary', 'SetFunction', 'SumLibrary',
                      'AddDevice', 'RemDevice', 'OpenDevice', 'CloseDevice', 'DoIO', 'SendIO', 'CheckIO', 'WaitIO',
                      'AbortIO', 'AddResource', 'RemResource', 'OpenResource', 'RawIOInit', 'RawMayGetChar',
                      'RawPutChar', 'RawDoFmt', 'GetCC', 'TypeOfMem', 'Procure', 'Vacate', 'OpenLibrary',
                      'InitSemaphore', 'ObtainSemaphore', 'ReleaseSemaphore', 'AttemptSemaphore',
                      'ObtainSemaphoreList', 'ReleaseSemaphoreList', 'FindSemaphore', 'AddSemaphore',
                      'RemSemaphore', 'SumKickData', 'AddMemList', 'CopyMem', 'CopyMemQuick', 'CacheClearU',
                      'CacheClearE', 'CacheControl', 'CreateIORequest', 'DeleteIORequest', 'CreateMsgPort',
                      'DeleteMsgPort', 'ObtainSemaphoreShared', 'AllocVec', 'FreeVec', 'CreatePool', 'DeletePool',
                      'AllocPooled', 'FreePooled'])},
    'dos': table(['Open', 'Close', 'Read', 'Write', 'Input', 'Output', 'Seek', 'DeleteFile', 'Rename', 'Lock',
                  'UnLock', 'DupLock', 'Examine', 'ExNext', 'Info', 'CreateDir', 'CurrentDir', 'IoErr',
                  'CreateProc', 'Exit', 'LoadSeg', 'UnLoadSeg', None, None, 'DeviceProc', 'SetComment',
                  'SetProtection', 'DateStamp', 'Delay', 'WaitForChar', 'ParentDir', 'IsInteractive', 'Execute']),
    'graphics': {**table(['BltBitMap', 'BltTemplate', 'ClearEOL', 'ClearScreen', 'TextLength', 'Text', 'SetFont',
                          'OpenFont', 'CloseFont', 'AskSoftStyle', 'SetSoftStyle', 'AddBob', 'AddVSprite',
                          'DoCollision', 'DrawGList', 'InitGels', 'InitMasks', 'RemIBob', 'RemVSprite',
                          'SetCollision', 'SortGList', 'AddAnimOb', 'Animate', 'GetGBuffers', 'InitGMasks',
                          'DrawEllipse', 'AreaEllipse', 'LoadRGB4', 'InitRastPort', 'InitVPort', 'MrgCop',
                          'MakeVPort', 'LoadView', 'WaitBlit', 'SetRast', 'Move', 'Draw', 'AreaMove', 'AreaDraw',
                          'AreaEnd', 'WaitTOF', 'QBlit', 'InitArea', 'SetRGB4', 'QBSBlit', 'BltClear', 'RectFill',
                          'BltPattern', 'ReadPixel', 'WritePixel', 'Flood', 'PolyDraw', 'SetAPen', 'SetBPen',
                          'SetDrMd', 'InitView', 'CBump', 'CMove', 'CWait', 'VBeamPos', 'InitBitMap',
                          'ScrollRaster', 'WaitBOVP', 'GetSprite', 'FreeSprite', 'ChangeSprite', 'MoveSprite',
                          'LockLayerRom', 'UnlockLayerRom', 'SyncSBitMap', 'CopySBitMap', 'OwnBlitter',
                          'DisownBlitter', 'InitTmpRas', 'AskFont', 'AddFont', 'RemFont', 'AllocRaster',
                          'FreeRaster', 'AndRectRegion', 'OrRectRegion', 'NewRegion', 'ClearRectRegion',
                          'ClearRegion', 'DisposeRegion', 'FreeVPortCopLists', 'FreeCopList', 'ClipBlit',
                          'XorRectRegion', 'FreeCprList', 'GetColorMap', 'FreeColorMap', 'GetRGB4', 'ScrollVPort',
                          'UCopperListInit', 'FreeGBuffers', 'BltBitMapRastPort', 'OrRegionRegion',
                          'XorRegionRegion', 'AndRegionRegion', 'SetRGB4CM', 'BltMaskBitMapRastPort']),
                 852: 'SetRGB32', 858: 'GetRGB32', 882: 'LoadRGB32', 894: 'SetABPenDrMd', 918: 'AllocBitMap',
                 924: 'FreeBitMap', 960: 'GetBitMapAttr', 1056: 'WriteChunkyPixels'},
    'intuition': {**table(['OpenIntuition', 'Intuition', 'AddGadget', 'ClearDMRequest', 'ClearMenuStrip',
                           'ClearPointer', 'CloseScreen', 'CloseWindow', 'CloseWorkBench', 'CurrentTime',
                           'DisplayAlert', 'DisplayBeep', 'DoubleClick', 'DrawBorder', 'DrawImage', 'EndRequest',
                           'GetDefPrefs', 'GetPrefs', 'InitRequester', 'ItemAddress', 'ModifyIDCMP', 'ModifyProp',
                           'MoveScreen', 'MoveWindow', 'OffGadget', 'OffMenu', 'OnGadget', 'OnMenu', 'OpenScreen',
                           'OpenWindow', 'OpenWorkBench', 'PrintIText', 'RefreshGadgets', 'RemoveGadget',
                           'ReportMouse', 'Request', 'ScreenToBack', 'ScreenToFront', 'SetDMRequest',
                           'SetMenuStrip', 'SetPointer', 'SetWindowTitles', 'ShowTitle', 'SizeWindow',
                           'ViewAddress', 'ViewPortAddress', 'WindowToBack', 'WindowToFront', 'WindowLimits',
                           'SetPrefs', 'IntuiTextLength', 'WBenchToBack', 'WBenchToFront', 'AutoRequest',
                           'BeginRefresh', 'BuildSysRequest', 'EndRefresh', 'FreeSysRequest', 'MakeScreen',
                           'RemakeDisplay', 'RethinkDisplay', 'AllocRemember', 'AlohaWorkbench', 'FreeRemember',
                           'LockIBase', 'UnlockIBase', 'GetScreenData', 'RefreshGList', 'AddGList', 'RemoveGList',
                           'ActivateWindow', 'RefreshWindowFrame', 'ActivateGadget', 'NewModifyProp',
                           'QueryOverscan', 'MoveWindowInFrontOf', 'ChangeWindowBox', 'SetEditHook',
                           'SetMouseQueue', 'ZipWindow', 'LockPubScreen', 'UnlockPubScreen', 'LockPubScreenList',
                           'UnlockPubScreenList', 'NextPubScreen', 'SetDefaultPubScreen', 'SetPubScreenModes',
                           'PubScreenStatus']),
                  606: 'OpenWindowTagList', 612: 'OpenScreenTagList'},
    'diskfont': table(['OpenDiskFont', 'AvailFonts']),
}

BASES.update({n: (n, lib) for n, lib in list(BASES.values())})

CALL = re.compile(r'\(\*\*\(code \*\*\)\((\w+) \+ -0x([0-9a-f]+)\)\)(?!\s*/\*)')
ALIAS = re.compile(r'\b(\w+) = (\w+);')
FUNC = re.compile(r'^/\* ===== ', re.M)

def annotate_function(text):
    local = {}
    for m in ALIAS.finditer(text):
        if m.group(2) in BASES: local[m.group(1)] = BASES[m.group(2)][1]
    def repl(m):
        base, off = m.group(1), int(m.group(2), 16)
        lib = BASES[base][1] if base in BASES else local.get(base)
        name = LVO.get(lib, {}).get(off) if lib else None
        return m.group(0) + (f' /* {lib}.{name} */' if name else '')
    text = CALL.sub(repl, text)
    for g, (n, _) in BASES.items():
        text = re.sub(rf'\b{g}\b', n, text)
    return text

def main(d):
    for f in sorted(pathlib.Path(d).glob('*.c')):
        src = f.read_text(encoding='latin-1')
        parts = FUNC.split(src)
        out = parts[0] + ''.join('/* ===== ' + annotate_function(p) for p in parts[1:])
        f.write_text(out, encoding='latin-1')
    print('annotated', len(list(pathlib.Path(d).glob('*.c'))), 'files')

if __name__ == '__main__':
    main(sys.argv[1])
