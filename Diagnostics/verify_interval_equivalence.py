"""Synthetic float32 interval equivalence audit; does not run Unity."""
import math, random, struct

def f32(x):
    return struct.unpack('f', struct.pack('f', x))[0]

def clamp(x):
    return min(1.0, max(0.0, x))

# A point contains kind and synthetic metadata, so preserved original
# endpoints must stay identical, not just their heights.
def subtract(points, lo, hi):
    out=[]
    for i in range(0,len(points),2):
        a,b=points[i:i+2]
        if hi<=a[0] or lo>=b[0]:
            out.extend((a,b)); continue
        if lo>a[0]: out.extend((a,(lo,'top','new')))
        if hi<b[0]: out.extend(((hi,'ceiling','new'),b))
    return sorted(out,key=lambda p:p[0])

def intervals(values, states, offset, first, last):
    for j in range(first,last):
        if not states[j] or not states[j+1]: continue
        a,b=values[j:j+2]
        if a>=0 and b>=0: continue
        lo=f32(offset+j);hi=f32(lo+1)
        if a>=0:
            lo=f32(lo+clamp(f32(a/f32(a-b))))
        if b>=0:
            hi=f32(f32(offset+j)+clamp(f32(a/f32(a-b))))
        if hi>lo: yield lo,hi

def compare(points,values,states,offset):
    old=points[:];new=points[:]
    old_cuts=0
    for lo,hi in intervals(values,states,offset,0,len(values)-1):
        old=subtract(old,lo,hi);old_cuts+=1
    first=max(0,math.floor(points[0][0])-offset)
    last=min(len(values)-1,math.ceil(points[-1][0])-offset)
    pending=None;new_cuts=0
    for lo,hi in intervals(values,states,offset,first,last):
        if pending and lo<=pending[1]:
            pending=(pending[0],max(pending[1],hi));continue
        if pending:
            new=subtract(new,*pending);new_cuts+=1
        pending=lo,hi
    if pending:
        new=subtract(new,*pending);new_cuts+=1
    assert old==new,(points,values,states,offset,old,new)
    return len(values),last-first+1 if last>first else 0,old_cuts,new_cuts

def points(heights):
    return [(f32(h),'ceiling' if i%2==0 else 'top',i) for i,h in enumerate(heights)]

if __name__=='__main__':
    rng=random.Random(102)
    examples=[
        ('20m chamber (all known)',points([0,80]),[-1.0 if 20<=j<=40 else 1.0 for j in range(113)],[True]*113,0),
        ('open surface entrance',points([0,52.75]),[-1.0 if j>=25 else 1.0 for j in range(81)],[True]*81,0),
        ('extension entirely above solid',points([0,32]),[-1.0]*65,[True]*65,48),
        ('disjoint solids, missing samples',points([0,20,35,50]),[-1.0]*81,[j not in (15,42) for j in range(81)],-10),
        ('touching intervals at exactly zero',points([0,8]),[-1.0,0.0,-1.0,1.0,-1.0,0.0,-1.0,1.0,1.0],[True]*9,0),
    ]
    for name,p,v,s,o in examples:
        a,b,c,d=compare(p,v,s,o)
        print(f'{name}: samples {a} -> {b}; cuts {c} -> {d}; identical')
    tested=0
    while tested<30000:
        i=tested
        length=rng.randint(2,180);offset=rng.randint(-160,160)
        if i%10==0: offset+=rng.choice([-999000,999000])
        heights=sorted(set(f32(offset+rng.randrange(-40,length+40)/rng.choice([1,1,2,4,8])) for _ in range(rng.randint(2,14))))
        if len(heights)%2:heights.pop()
        if len(heights)<2:continue
        p=points(heights)
        vals=[f32(rng.choice([-1,-1,0,1, rng.uniform(-8,8)])) for _ in range(length)]
        sts=[rng.random()>=0.1 for _ in vals]
        compare(p,vals,sts,offset)
        tested+=1
    print('PASS: 30,000 randomized cases + 5 specific cases; preserved endpoints and metadata.')
