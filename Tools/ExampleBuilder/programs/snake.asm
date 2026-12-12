; Snake for the Computer example.
; The screen is 16 x 16; pixel address = 16 * y + x, y counted from the bottom.
; W A S D steer; after a crash any key starts a new game.

equ DIR   0x00      ; how the head moves: 1 right, 255 left, 16 up, 240 down
equ NEXT  0x01      ; the direction of the last key press
equ HEAD  0x02      ; where the head is
equ HI    0x03      ; the head's place in the ring of body positions (0-31)
equ TI    0x04      ; the tail's place in the ring
equ GROW  0x05      ; how many more steps the tail stays put
equ SCORE 0x06      ; two decimal digits
equ FOOD  0x07
equ T0    0x08
equ CNT   0x09
equ T1    0x0A
equ ATE   0x0B
equ RING  0x20      ; RAM 0x20-0x3F: the body, oldest (tail) to newest (head)

equ DELAY 60        ; how long the snake waits between steps
equ BLACK 0x80      ; OUT 128 + colour draws a pixel (colour = rrggbb)
equ WALL  0x95
equ GREEN 0x8C
equ RED   0xB0
equ FOODCOLOUR 0x30

start:
        LD 0                ; clear the screen
clear:  OUT BLACK
        ADD 1
        JNZ clear
        LD 0                ; walls along the bottom and the top
wall1:  OUT WALL
        ST [T0]
        ADD 240
        OUT WALL
        LD [T0]
        ADD 1
        CMP 16
        JNZ wall1
        LD 16               ; and along the sides
wall2:  OUT WALL
        ADD 15
        OUT WALL
        ADD 1
        CMP 240
        JNZ wall2

        LD 1                ; a snake of three, going right
        ST [DIR]
        ST [NEXT]
        LD 0
        ST [TI]
        ST [GROW]
        ST [ATE]
        ST [SCORE]
        OUT 0
        LD 0x86
        ST [RING]
        OUT GREEN
        LD 0x87
        ST [RING+1]
        OUT GREEN
        LD 0x88
        ST [RING+2]
        OUT GREEN
        ST [HEAD]
        LD 2
        ST [HI]

newfood:
        IN 1                ; a random place that is still empty
        ST [FOOD]
        IN 2
        JNZ newfood
        LD [FOOD]
        OUT RED

loop:   LD DELAY            ; wait, watching the keys
        ST [CNT]
wait:   IN 0
        JZ nokey
        ST [T1]
        AND 1
        JZ notw
        LD 16
        JMP setdir
notw:   LD [T1]
        AND 2
        JZ nota
        LD 255
        JMP setdir
nota:   LD [T1]
        AND 4
        JZ nots
        LD 240
        JMP setdir
nots:   LD 1
setdir: ST [T0]
        ADD [DIR]           ; turning right round is not allowed
        JZ nokey
        LD [T0]
        ST [NEXT]
nokey:  LD [CNT]
        SUB 1
        ST [CNT]
        JNZ wait

        LD [NEXT]           ; one step
        ST [DIR]
        ADD [HEAD]
        ST [T0]
        IN 2                ; what is there?
        JZ move
        CMP FOODCOLOUR
        JNZ dead
        LD 1                ; food: grow by one and add a point
        ST [ATE]
        LD [GROW]
        ADD 1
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
shown:  LD [SCORE]
        OUT 0

move:   LD [T0]             ; draw the new head and remember it
        ST [HEAD]
        OUT GREEN
        LD [HI]
        ADD 1
        AND 31
        ST [HI]
        OR RING
        ST [T1]
        LDX [T1]
        LD [HEAD]
        ST [X]

        LD [GROW]           ; growing: the tail stays (unless the ring is full)
        JZ erase
        LD [HI]
        SUB [TI]
        AND 31
        CMP 31
        JZ erase
        LD [GROW]
        SUB 1
        ST [GROW]
        JMP tail
erase:  LD [TI]             ; not growing: the tail moves on
        OR RING
        ST [T1]
        LDX [T1]
        LD [X]
        OUT BLACK
        LD [TI]
        ADD 1
        AND 31
        ST [TI]
tail:   LD [ATE]
        JZ loop
        LD 0
        ST [ATE]
        JMP newfood

dead:   IN 0                ; crashed: wait for a key, then start again
        JNZ dead
dead2:  IN 0
        JZ dead2
        JMP start
