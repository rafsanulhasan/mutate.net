"""skip_slow.py <clone>: marks the tests of slow-tests.txt (Class.Method or Class.* per line) as skipped, so that a mutation run of mutate.net's own
code takes hours and not days. Use a clone made for it: the test files are changed."""
import glob
import os
import re
import sys

root=sys.argv[1]; want=[l.split() for l in open(os.path.join(os.path.dirname(os.path.abspath(__file__)), 'slow-tests.txt')) if l.strip()]
files={f:open(f,encoding='utf-8-sig',newline='').read().split('\n') for f in glob.glob(root+'/tests/Mutate.*.Tests/*.cs')}
for t, in want:
    c,m=t.split('.'); done=False
    for f,L in files.items():
        if not any(re.search(rf'class {c}\b',x) for x in L): continue
        for i,x in enumerate(L):
            if m=='*' and re.search(r'^\s*\[(Fact|Theory)\b',x) and 'Skip =' not in x:
                a=re.search(r'\[(Fact|Theory)(\((.*?)\))?',x); old=a.group(3)
                L[i]=x[:a.start()]+f'[{a.group(1)}(Skip = "Too slow for a mutation run"'+(', '+old if old else '')+')'+x[a.end():]; done=True
            elif m!='*' and re.search(rf'\bpublic\b.*\b{m}\(',x):
                j=i
                while not re.search(r'\[(Fact|Theory)\b',L[j]): j-=1
                if 'Skip =' not in L[j]:
                    a=re.search(r'\[(Fact|Theory)(\((.*?)\))?',L[j])
                    old=a.group(3); new=f'[{a.group(1)}(Skip = "Too slow for a mutation run"'+(', '+old if old else '')+')'
                    L[j]=L[j][:a.start()]+new+L[j][a.end():]
                done=True
        if done: open(f,'w',encoding='utf-8',newline='').write('\n'.join(L)); break
    print('ok ' if done else 'MISSING',t)
