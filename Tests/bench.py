"""Small independent workloads for SQLite commits and JSON size, with synthetic records."""
import json,sqlite3,tempfile,time,statistics,pathlib
def run(batch):
    with tempfile.TemporaryDirectory(dir='.') as tmp:
        con=sqlite3.connect(pathlib.Path(tmp)/'test.sqlite')
        con.executescript('CREATE TABLE chat(ts REAL, login TEXT, name TEXT, stream TEXT);CREATE INDEX chat_ts ON chat(ts);CREATE INDEX chat_stream ON chat(stream);CREATE TABLE words(ts REAL,stream TEXT,word TEXT);CREATE INDEX words_ts ON words(ts);CREATE INDEX words_stream ON words(stream);')
        start=time.perf_counter()
        for i in range(512):
            con.execute('insert into chat values(?,?,?,?)',(i,'user','User','stream'))
            if not batch:con.commit()
            for word in ('one','two','three','four'):
                con.execute('insert into words values(?,?,?)',(i,'stream',word))
                if not batch:con.commit()
            if batch and i%64==63:con.commit()
        ms=(time.perf_counter()-start)*1000
        assert con.execute('select count(*) from words').fetchone()==(2048,)
        assert con.execute('pragma quick_check').fetchone()==('ok',)
        con.close()
        return ms
def size(x):return len(json.dumps(x,separators=(',',':')).encode())
results={False:[],True:[]}
for n in range(5):
    for batch in (False,True) if n%2==0 else (True,False):results[batch].append(run(batch))
for key,times in results.items(): print('batch',key,'median ms',round(statistics.median(times),2))
queue=[dict(id=str(n),title='Sample '+str(n),duration=100) for n in range(100)]
state=dict(ok=True,data=dict(music=dict(current=dict(position=12),queue=queue)))
patch=dict(ok=True,patch=dict(music=dict(current=dict(position=12))))
print('JSON bytes',size(state),size(patch))
