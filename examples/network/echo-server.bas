! echo-server.bas — a small terminal echo server. CLI only.  @category Network
! Run:  arcade-basic serve examples/network/echo-server.bas --web
! Or:   nc 127.0.0.1 8080
!
! TCPLISTEN defaults to 127.0.0.1. Use serve --allow-remote --behind-proxy
! and TCPLISTEN(8080, "0.0.0.0") only when a TLS proxy is in front.

LET PORT = 8080
LET LISTENER = TCPLISTEN(PORT)
IF LISTENER = 0 THEN PRINT "listen failed: "; TCPERROR$ : END

PRINT "echo server on 127.0.0.1:"; TCPPORT(LISTENER)
PRINT "press Ctrl+C to stop."

DO
  LET CLIENT = TCPACCEPT(LISTENER)
  IF CLIENT = 0 THEN
    SLEEP 0.05
  ELSE
    PRINT "client "; TCPADDRESS$(CLIENT)
    CALL HandleClient(CLIENT)
    CLOSE #CLIENT
  END IF
LOOP

SUB HandleClient(C)
  DO
    IF TCPCONNECTED(C) = 0 THEN EXIT DO
    IF TCPREADY(C) = 0 THEN
      SLEEP 0.02
    ELSE
      LINE INPUT #C: TEXT$
      PRINT #C: "echo: "; TEXT$
      PRINT "["; TCPADDRESS$(C); "] "; TEXT$
    END IF
  LOOP
END SUB
