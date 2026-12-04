! maze3d-textures.bas — the 3D maze's textures: nine 16 x 16 pictures and their     @library
! colours. A library of maze3d.bas (LIBRARY "maze3d-textures.bas"): a MODULE that sets
! the colours (SET COLOR MIX) and reads the pictures into TEX as it starts up, before
! the game runs. In the playground each picture has an "Edit picture" label.

MODULE TEXTURES
  ! ---- textures: 16 x 16, one digit per texel (0 the darkest .. 3) --------------
  ! Nine of them: five for walls, the floor, the ceiling, and two sprites (the key
  ! and a gem, where . is see-through: -1). Each is kept twice, lit and shaded:
  ! TEX(2t, x, y) and TEX(2t + 1, x, y) are colour indices.
  PUBLIC TW, TSLOT(9), FLOORTEX, TEX(17, 15, 15)
  LET TW = 16                        ! texels across and down
  LET SHADE = 0.6                    ! how much darker shaded surfaces are
  LET TSLOT(1) = 0                   ! stone
  LET TSLOT(2) = 2                   ! brick
  LET TSLOT(3) = 4                   ! wood
  LET TSLOT(4) = 6                   ! tiles
  LET TSLOT(9) = 8                   ! the door
  LET FLOORTEX = 10                  ! the floor; the ceiling is FLOORTEX + 2
  ! Each texture's four colours (red, green, blue, 0-1). Texture t's colour c is
  ! 16 + 8t + c lit and 20 + 8t + c shaded: colours 16-87. The colours and the
  ! pictures are in resources/maze3d.pic, included here as if its DATA lines were
  ! written below; the IDE edits its pictures with its picture editor.
  DATA FILE "resources/maze3d.pic"
  FOR TT = 0 TO 8
    FOR C = 0 TO 3
      READ CR, CG, CB
      SET COLOR MIX (16 + 8 * TT + C) CR, CG, CB
      SET COLOR MIX (20 + 8 * TT + C) CR * SHADE, CG * SHADE, CB * SHADE
    NEXT C
  NEXT TT
  FOR TT = 0 TO 8
    FOR Y = 0 TO TW - 1
      READ ROW$
      FOR X = 0 TO TW - 1
        IF MID$(ROW$, X + 1, 1) = "." THEN
          LET TEX(2 * TT, X, Y) = -1
          LET TEX(2 * TT + 1, X, Y) = -1
        ELSE
          LET C = VAL(MID$(ROW$, X + 1, 1))
          LET TEX(2 * TT, X, Y) = 16 + 8 * TT + C
          LET TEX(2 * TT + 1, X, Y) = 20 + 8 * TT + C
        END IF
      NEXT X
    NEXT Y
  NEXT TT
END MODULE
