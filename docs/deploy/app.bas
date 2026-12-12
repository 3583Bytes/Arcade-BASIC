! Container sample: binds the container interface, so it is reachable only
! from the private Docker network. The Dockerfile starts it with
! --allow-remote --behind-proxy. Do not publish port 8080.
!
! Replace this file with your program. Keep the listener on 0.0.0.0 only when
! a proxy in another container must reach it.

LET LISTENER = TCPLISTEN(8080, "0.0.0.0")
IF LISTENER = 0 THEN
  PRINT "listen failed: "; TCPERROR$
ELSE
  PRINT "listening on port "; TCPPORT(LISTENER)
  DO
    LET CLIENT = TCPACCEPT(LISTENER)
    IF CLIENT = 0 THEN
      SLEEP 0.05
    ELSE
      WHEN EXCEPTION IN
        LINE INPUT #CLIENT: TEXT$
        PRINT #CLIENT: "echo: "; TEXT$
      USE
        PRINT "client closed: "; TCPERROR$
      END WHEN
      CLOSE #CLIENT
    END IF
  LOOP
END IF
