#!/usr/bin/env python3
import subprocess, tempfile, pathlib, struct, zlib
ROOT=pathlib.Path(__file__).resolve().parents[1]
with tempfile.TemporaryDirectory() as temp:
    p=pathlib.Path(temp);src=p/'source';exe=p/'helper';preview=p/'preview.png'
    subprocess.run(['python3',str(ROOT/'tools/Prepare-PlcEngine.py'),'--output',str(src)],check=True)
    subprocess.run(['g++','-std=c++11','-Wall','-Wextra','-Werror','-pthread','-I'+str(src/'vncviewer'),str(ROOT/'tests/plc_helpers_test.cxx'),str(src/'vncviewer/PlcTcp.cxx'),str(src/'vncviewer/PlcPreview.cxx'),str(src/'vncviewer/PlcDiagnostics.cxx'),'-lz','-o',str(exe)],check=True)
    subprocess.run([str(exe),str(preview)],check=True)
    subprocess.run(['g++','-std=c++11','-Wall','-Wextra','-fsyntax-only','-I'+str(src/'common'),str(src/'common/rfb/H264Decoder.cxx'),str(src/'common/rfb/CConnection.cxx')],check=True)
    print('RFB source syntax PASS (not a linked engine or Media Foundation test)')
    data=preview.read_bytes();assert data[:8]==b'\x89PNG\r\n\x1a\n';pos=8;chunks={}
    while pos<len(data):
        size=struct.unpack_from('>I',data,pos)[0];typ=data[pos+4:pos+8];payload=data[pos+8:pos+8+size];crc=struct.unpack_from('>I',data,pos+8+size)[0];assert zlib.crc32(typ+payload)==crc;chunks[typ]=payload;pos+=size+12
    assert struct.unpack('>IIBBBBB',chunks[b'IHDR'])==(2,1,8,2,0,0,0)
    assert zlib.decompress(chunks[b'IDAT'])==bytes([0,0,0,255,255,255,0])
    print('Independent PNG decoding and CRC validation PASS')
