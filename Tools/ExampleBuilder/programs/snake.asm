; Snake for the Computer example, on the 64 x 64 screen.
; A pixel is X, the accumulator, and Y, set beforehand with OUT SETY; y counts from the bottom.
; W A S D steer; after a crash any key starts a new game.
; The snake is kept on the screen itself: the shade of green of every part of the body says
; which way the next part is, so the tail can follow the body and the snake can grow as long
; as the screen allows (the RAM only holds where the head and the tail are).

equ DIR   0x00      ; how the head moves: 0 right, 1 up, 4 left, 5 down
equ NEXT  0x01      ; the way of the last key press
equ HX    0x02      ; the head
equ HY    0x03
equ TX    0x04      ; the tail
equ TY    0x05
equ GROW  0x06      ; how many more steps the tail stays put
equ SCORE 0x07      ; two decimal digits
equ FX    0x08
equ T0    0x09
equ T1    0x0A
equ CNT   0x0B
equ ATE   0x0C

equ DELAY 24        ; how long the snake waits between steps
equ GROWBY 3        ; how much longer a piece of food makes it
equ SETY  64        ; OUT 64: Y = A
equ CLEAR 32        ; OUT 32: the whole screen black
equ BLACK 0x80      ; OUT 128 + colour: pixel A, Y gets the colour (rrggbb)
equ WALL  0x95
equ RED   0xB0
equ FOODCOLOUR 0x30
equ GORIGHT 0x88    ; the body, by where its next part is: right, up, left, down
equ GOUP    0x89
equ GOLEFT  0x8C
equ GODOWN  0x8D

start:
        LD 0
        OUT CLEAR
        ST [T0]
walls1: LD 0                ; the bottom and the top row
        OUT SETY
        LD [T0]
        OUT WALL
        LD 63
        OUT SETY
        LD [T0]
        OUT WALL
        ADD 1
        ST [T0]
        CMP 64
        JNZ walls1
        LD 1
        ST [T0]
walls2: OUT SETY            ; the left and the right column
        LD 0
        OUT WALL
        LD 63
        OUT WALL
        LD [T0]
        ADD 1
        ST [T0]
        CMP 63
        JNZ walls2

        LD 32               ; a snake of three in the middle, going right
        ST [HY]
        ST [TY]
        OUT SETY
        LD 30
        ST [TX]
        OUT GORIGHT
        LD 31
        OUT GORIGHT
        LD 32
        ST [HX]
        OUT GORIGHT
        LD 0
        ST [DIR]
        ST [NEXT]
        ST [GROW]
        ST [ATE]
        ST [SCORE]
        OUT 0

newfood:
        IN 1                ; a random place that is still empty
        AND 63
        OUT SETY
        IN 1
        XOR [HX]
        AND 63
        ST [FX]
        IN 2
        JNZ newfood
        LD [FX]
        OUT RED

loop:   LD DELAY            ; wait, watching the keys
        ST [CNT]
wait:   IN 0
        JZ nokey
        ST [T1]
        AND 1
        JZ notw
        LD 1
        JMP setdir
notw:   LD [T1]
        AND 2
        JZ nota
        LD 4
        JMP setdir
nota:   LD [T1]
        AND 4
        JZ nots
        LD 5
        JMP setdir
nots:   LD 0
setdir: ST [T0]
        XOR [DIR]           ; turning right round is not allowed
        CMP 4
        JZ nokey
        LD [T0]
        ST [NEXT]
nokey:  LD [CNT]
        SUB 1
        ST [CNT]
        JNZ wait

        LD [HY]             ; one step: the old head gets the shade of the way it went
        OUT SETY
        LD [NEXT]
        ST [DIR]
        JZ right
        CMP 1
        JZ up
        CMP 4
        JZ left
        LD [HX]             ; down
        OUT GODOWN
        LD [HY]
        SUB 1
        ST [HY]
        JMP moved
right:  LD [HX]
        OUT GORIGHT
        ADD 1
        ST [HX]
        JMP moved
up:     LD [HX]
        OUT GOUP
        LD [HY]
        ADD 1
        ST [HY]
        JMP moved
left:   LD [HX]
        OUT GOLEFT
        SUB 1
        ST [HX]

moved:  LD [GROW]           ; the tail first, so the head may take the cell the tail leaves
        JZ erase
        SUB 1               ; growing: the tail stays where it is
        ST [GROW]
        JMP check
erase:  LD [TY]             ; not growing: the tail follows its shade of green
        OUT SETY
        LD [TX]
        IN 2
        AND 5
        ST [T0]
        LD [TX]
        OUT BLACK
        LD [T0]
        JZ tright
        CMP 1
        JZ tup
        CMP 4
        JZ tleft
        LD [TY]
        SUB 1
        ST [TY]
        JMP check
tright: LD [TX]
        ADD 1
        ST [TX]
        JMP check
tup:    LD [TY]
        ADD 1
        ST [TY]
        JMP check
tleft:  LD [TX]
        SUB 1
        ST [TX]

check:  LD [HY]             ; what is where the head goes?
        OUT SETY
        LD [HX]
        IN 2
        JZ head
        CMP FOODCOLOUR
        JNZ dead
        LD 1                ; food: grow and add a point
        ST [ATE]
        LD [GROW]
        ADD GROWBY
        ST [GROW]
        LD [SCORE]
        ADD 1
        ST [SCORE]
        AND 0x0F
        CMP 10
        JNZ shown
        LD [SCORE]
        ADD 6
        ST [SCORE]
        CMP 0xA0            ; two digits: the score stops at 99
        JNZ shown
        LD 0x99
        ST [SCORE]
shown:  LD [SCORE]
        OUT 0
head:   LD [HY]             ; draw the new head
        OUT SETY
        LD [HX]
        OUT GORIGHT
        LD [ATE]
        JZ loop
        LD 0
        ST [ATE]
        JMP newfood

dead:   IN 0                ; crashed: wait for a key, then start again
        JNZ dead
dead2:  IN 0
        JZ dead2
        JMP start
