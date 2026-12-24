"""Draws the pictures of the map events (own work, not from the pack): python3 tools/make_event_art.py"""
import pathlib, struct, zlib

OUT = pathlib.Path(__file__).resolve().parent.parent / "assets/textures"

# 16x16 pictures, one character per pixel.
C={'.':(0,0,0,0),'k':(36,24,20,255),'b':(138,86,43,255),'B':(176,116,60,255),'y':(240,196,72,255),
   'g':(128,132,140,255),'G':(180,186,196,255),'d':(78,80,90,255),'r':(190,60,54,255),'w':(236,226,200,255)}
def png(path,rows):
    assert len(rows)==16 and all(len(r)==16 for r in rows),path
    raw=b''.join(b'\0'+bytes(v for ch in r for v in C[ch]) for r in rows)
    def chunk(t,d): return struct.pack('>I',len(d))+t+d+struct.pack('>I',zlib.crc32(t+d))
    open(path,'wb').write(b'\x89PNG\r\n\x1a\n'+chunk(b'IHDR',struct.pack('>IIBBBBB',16,16,8,6,0,0,0))+chunk(b'IDAT',zlib.compress(raw,9))+chunk(b'IEND',b''))
e='.'*16
chest=[e]*4+['..kkkkkkkkkkkk..','.kBBBBBBBBBBBBk.','.kbbbbbbbbbbbbk.','.kkkkkkyykkkkkk.','.kBBBBByyBBBBBk.','.kBBBBBkkBBBBBk.','.kbbbbbbbbbbbbk.','.kBBBBBBBBBBBBk.','.kbbbbbbbbbbbbk.','.kkkkkkkkkkkkkk.',e,e]
opened=[e]*2+['..kkkkkkkkkkkk..','.kbbbbbbbbbbbbk.','.kbbbbbbbbbbbbk.','.kkkkkkkkkkkkkk.','.kkkkkkkkkkkkkk.','.kkkkkkkkkkkkkk.','.kBBBBByyBBBBBk.','.kBBBBBkkBBBBBk.','.kbbbbbbbbbbbbk.','.kBBBBBBBBBBBBk.','.kbbbbbbbbbbbbk.','.kkkkkkkkkkkkkk.',e,e]
post='.kdk.kdk.kdk.kdk'
gate=[e,'kkkkkkkkkkkkkkkk','kGGGGGGGGGGGGGGk','kkkkkkkkkkkkkkkk']+[post]*4+['kkkkkkkkkkkkkkkk','kGGGGGGyyGGGGGGk','kkkkkkkkkkkkkkkk']+[post]*4+[e]
gateopen=[e,'kk............kk','kG............Gk','kk............kk']+['kd............dk']*11+[e]
fence=[e]*3+['..kk........kk..','.kBBk......kBBk.','kkbbkkkkkkkkbbkk','kBBBBBBBBBBBBBBk','kkbbkkkkkkkkbbkk','.kbbk......kbbk.','kkbbkkkkkkkkbbkk','kBBBBBBBBBBBBBBk','kkbbkkkkkkkkbbkk','.kbbk......kbbk.','.kbbk......kbbk.','.kkkk......kkkk.',e]
leverL=[e]*3+['..rr............','.rrrr...........','..rrk...........','....Gk..........','.....Gk.........','......Gk........','.......Gk.......','........Gk......','.....kkkkkkk....','....kgGGGGGgk...','....kggggggk....','....kkkkkkkk....',e]
leverR=[r[::-1] for r in leverL]
spike=['..k.....k.......','.kGk...kGk......','.kGk...kGk......','kdddk.kdddk.....']
spikes=[e,e]+spike+[e,e,e,e]+['........'+r[:8] for r in spike]+[e,e]
spikes=spikes[:16]
sign=[e]*2+['.kkkkkkkkkkkkkk.','.kBBBBBBBBBBBBk.','.kBkkkkBkkkBkBk.','.kBBBBBBBBBBBBk.','.kBkkBkkkkkBBBk.','.kBBBBBBBBBBBBk.','.kkkkkkkkkkkkkk.','......kbbk......','......kbbk......','......kbbk......','......kbbk......','......kbbk......','.....kkkkkk.....',e]
pics={'chest':chest,'chest-open':opened,'gate':gate,'gate-open':gateopen,'fence':fence,'lever-off':leverL,'lever-on':leverR,'spikes':spikes,'sign':sign}
for name, rows in pics.items():
    png(OUT / f'event-{name}.png', rows)
