! echo-client.bas — talk to echo-server.bas. CLI only.  @category Network
! Run the server first, then: arcade-basic run examples/network/echo-client.bas

LET SERVER$ = "127.0.0.1"
LET PORT = 8080

LET C = TCPCONNECT(SERVER$, PORT)
IF C = 0 THEN PRINT "connect failed: "; TCPERROR$ : END

PRINT "connected to "; TCPADDRESS$(C)
PRINT "type a line, or quit to stop."

DO
  LINE INPUT "> "; TEXT$
  IF TEXT$ = "quit" THEN EXIT DO
  PRINT #C: TEXT$

  DO
    IF TCPCONNECTED(C) = 0 THEN
      PRINT "server disconnected."
      EXIT DO
    END IF
    IF TCPREADY(C) <> 0 THEN EXIT DO
    SLEEP 0.02
  LOOP

  IF TCPCONNECTED(C) = 0 THEN EXIT DO
  LINE INPUT #C: REPLY$
  PRINT REPLY$
LOOP

CLOSE #C
