! chat-server.bas — up to 8 clients, one line broadcast. CLI only.  @category Network
! Run: arcade-basic serve examples/network/chat-server.bas --web
! Connect with several terminals: nc 127.0.0.1 8081

LET PORT = 8081
LET SLOTS = 8
DIM CLIENT(SLOTS)
DIM NAME$(SLOTS)

LET LISTENER = TCPLISTEN(PORT)
IF LISTENER = 0 THEN PRINT "listen failed: "; TCPERROR$ : END
PRINT "chat server on 127.0.0.1:"; TCPPORT(LISTENER)
PRINT "press Ctrl+C to stop."

DO
  LET NEWCLIENT = TCPACCEPT(LISTENER)
  IF NEWCLIENT <> 0 THEN
    LET SLOT = 0
    FOR I = 1 TO SLOTS
      IF CLIENT(I) = 0 AND SLOT = 0 THEN LET SLOT = I
    NEXT I
    IF SLOT = 0 THEN
      PRINT #NEWCLIENT: "*** server is full"
      CLOSE #NEWCLIENT
    ELSE
      CLIENT(SLOT) = NEWCLIENT
      NAME$(SLOT) = TCPADDRESS$(NEWCLIENT)
      PRINT NAME$(SLOT); " joined"
      CALL Broadcast("*** " & NAME$(SLOT) & " joined")
    END IF
  END IF

  FOR I = 1 TO SLOTS
    IF CLIENT(I) <> 0 THEN
      IF TCPCONNECTED(CLIENT(I)) = 0 THEN
        CALL Drop(I)
      ELSEIF TCPREADY(CLIENT(I)) <> 0 THEN
        WHEN EXCEPTION IN
          LINE INPUT #CLIENT(I): TEXT$
        USE
          CALL Drop(I)
        END WHEN
        IF CLIENT(I) <> 0 THEN
          IF TEXT$ = "/quit" THEN
            CALL Drop(I)
          ELSE
            CALL Broadcast(NAME$(I) & ": " & TEXT$)
          END IF
        END IF
      END IF
    END IF
  NEXT I

  SLEEP 0.02
LOOP

SUB Drop(SLOT)
  IF CLIENT(SLOT) = 0 THEN EXIT SUB
  CLOSE #CLIENT(SLOT)
  PRINT NAME$(SLOT); " left"
  CALL Broadcast("*** " & NAME$(SLOT) & " left")
  CLIENT(SLOT) = 0
  NAME$(SLOT) = ""
END SUB

SUB Broadcast(MESSAGE$)
  FOR J = 1 TO SLOTS
    IF CLIENT(J) <> 0 THEN
      WHEN EXCEPTION IN
        PRINT #CLIENT(J): MESSAGE$
      USE
        CLIENT(J) = 0
      END WHEN
    END IF
  NEXT J
END SUB
