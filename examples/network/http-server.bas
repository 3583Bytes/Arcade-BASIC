! http-server.bas — a fixed, non-reflecting HTTP/1.0 response. CLI only.  @category Network
! Run: arcade-basic serve examples/network/http-server.bas
! Put Caddy or another TLS proxy in front; do not expose this port directly.

LET PORT = 8082
LET LISTENER = TCPLISTEN(PORT)
IF LISTENER = 0 THEN PRINT "listen failed: "; TCPERROR$ : END

PRINT "http server on 127.0.0.1:"; TCPPORT(LISTENER)
PRINT "press Ctrl+C to stop."

DO
  LET C = TCPACCEPT(LISTENER)
  IF C = 0 THEN
    SLEEP 0.02
  ELSE
    WHEN EXCEPTION IN
      CALL HandleRequest(C)
    USE
      PRINT "request failed: "; EXTEXT$
    END WHEN
    CLOSE #C
  END IF
LOOP

SUB HandleRequest(C)
  LET BODY$ = "Hello from Arcade BASIC."

  LINE INPUT #C: REQUEST$
  IF REQUEST$ = "" THEN
    CALL SendStatus(C, "HTTP/1.0 400 Bad Request", "Bad Request")
    EXIT SUB
  END IF

  LET METHOD$ = LEFT$(REQUEST$, 3)
  IF METHOD$ <> "GET" THEN
    CALL SendStatus(C, "HTTP/1.0 405 Method Not Allowed", "Method Not Allowed")
    EXIT SUB
  END IF

  FOR H = 1 TO 100
    LINE INPUT #C: HEADER$
    IF HEADER$ = "" THEN EXIT FOR
  NEXT H
  IF H > 100 THEN
    CALL SendStatus(C, "HTTP/1.0 431 Request Header Fields Too Large", "Request Header Fields Too Large")
    EXIT SUB
  END IF

  PRINT #C: "HTTP/1.0 200 OK"
  PRINT #C: "Content-Type: text/plain; charset=utf-8"
  PRINT #C: "Content-Length: "; LEN(BODY$)
  PRINT #C: "Connection: close"
  PRINT #C: ""
  PRINT #C: BODY$;
END SUB

SUB SendStatus(C, STATUS$, TEXT$)
  PRINT #C: STATUS$
  PRINT #C: "Content-Type: text/plain; charset=utf-8"
  PRINT #C: "Content-Length: "; LEN(TEXT$)
  PRINT #C: "Connection: close"
  PRINT #C: ""
  PRINT #C: TEXT$;
END SUB
