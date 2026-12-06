// Captures USB keyboard-wedge bursts (barcode cards and RFID readers) that end in Enter
// and posts them to the kiosk. A focused field still accepts a slow, typed code.
(function () {
  var timeoutSeconds = Number(document.body.dataset.timeoutSeconds || "0");
  var returnHome = document.body.dataset.returnHome;
  if (returnHome && timeoutSeconds > 0) {
    var idleTimer = 0;
    var lastPulse = 0;
    var resetIdle = function () {
      window.clearTimeout(idleTimer);
      idleTimer = window.setTimeout(postLogout, timeoutSeconds * 1000);

      if (!document.body.dataset.holdSession) {
        return;
      }

      var now = performance.now();
      if (now - lastPulse > 10000) {
        lastPulse = now;
        var field = document.querySelector("[data-scan-form] input[name='__RequestVerificationToken']");
        fetch(document.body.dataset.pulseUrl, {
          method: "POST",
          credentials: "same-origin",
          headers: { "RequestVerificationToken": field ? field.value : "" }
        }).then(function (response) {
          if (response.status === 401) {
            postLogout();
          }
        }).catch(function () { });
      }
    };
    ["pointerdown", "keydown", "touchstart"].forEach(function (name) {
      document.addEventListener(name, resetIdle, { passive: true });
    });
    resetIdle();
  }

  function postLogout() {
    var form = document.getElementById("kiosk-logout");
    if (!form || form.dataset.submitted) {
      return;
    }
    form.dataset.submitted = "1";
    form.submit();
  }

  var form = document.querySelector("[data-scan-form]");
  var input = document.querySelector("[data-scan-input]");
  if (!form || !input) {
    return;
  }

  var buffer = "";
  var lastKey = 0;
  var submitting = false;
  var burstMs = 50;

  function token() {
    var field = form.querySelector("input[name='__RequestVerificationToken']");
    return field ? field.value : "";
  }

  function submitCode(code) {
    if (!code || submitting) {
      return;
    }
    input.value = code;
    if (typeof form.requestSubmit === "function") {
      form.requestSubmit();
    } else {
      form.submit();
    }
  }

  form.addEventListener("submit", function (event) {
    if (submitting || !input.value.trim()) {
      event.preventDefault();
      return;
    }
    submitting = true;
  });

  document.addEventListener("keydown", function (event) {
    var now = performance.now();
    if (now - lastKey > burstMs) {
      buffer = "";
    }
    lastKey = now;

    if (event.key === "Enter") {
      var fromField = event.target === input;
      var code = (fromField ? input.value : buffer).trim();
      buffer = "";
      if (!code || fromField) {
        return;
      }
      event.preventDefault();
      submitCode(code);
      return;
    }

    if (event.key.length === 1 && event.target !== input) {
      buffer += event.key;
    }
  });

  function focusScan() {
    var active = document.activeElement;
    if (active && active.closest && active.closest("button, a, input, textarea, select") && active !== input) {
      return;
    }
    input.focus();
  }

  input.focus();
  document.addEventListener("pointerup", function () {
    window.setTimeout(focusScan, 0);
  });

  if (window.signalR) {
    var connection = new signalR.HubConnectionBuilder()
      .withUrl("/hubs/rfid")
      .withAutomaticReconnect()
      .build();
    connection.on("tagRead", function (tagId) {
      if (tagId) {
        submitCode(String(tagId));
      }
    });
    connection.start().catch(function () {
      // Keyboard wedge still works when the hub is down.
    });
  }

  var kind = document.body.dataset.flashKind;
  if (kind === "success" || kind === "error") {
    try {
      var AudioCtx = window.AudioContext || window.webkitAudioContext;
      if (AudioCtx) {
        var ctx = new AudioCtx();
        var osc = ctx.createOscillator();
        var gain = ctx.createGain();
        osc.frequency.value = kind === "success" ? 880 : 196;
        gain.gain.value = 0.04;
        osc.connect(gain);
        gain.connect(ctx.destination);
        osc.start();
        osc.stop(ctx.currentTime + 0.12);
      }
    } catch (error) {
      // Visual feedback still stands if the browser blocks sound.
    }
  }

  var gallery = document.querySelector("[data-book-gallery]");
  if (gallery) {
    var cards = Array.prototype.slice.call(gallery.querySelectorAll(".gallery-card"));
    if (cards.length > 1) {
      var galleryTimer = 0;

      function resetGalleryTimer() {
        window.clearInterval(galleryTimer);
        galleryTimer = window.setInterval(function () {
          var firstCard = cards[0];
          var cardGap = parseFloat(window.getComputedStyle(gallery).gap) || 0;
          var advance = firstCard.getBoundingClientRect().width + cardGap;
          var nextLeft = gallery.scrollLeft + advance;

          if (nextLeft + gallery.clientWidth >= gallery.scrollWidth - 2) {
            nextLeft = 0;
          }

          gallery.scrollTo({ left: nextLeft, behavior: "smooth" });
        }, 4000);
      }

      function pauseGalleryTimer() {
        window.clearInterval(galleryTimer);
      }

      var dragging = false;
      var dragStartX = 0;
      var dragStartScroll = 0;

      gallery.addEventListener("pointerdown", function (event) {
        if (event.pointerType === "mouse") {
          return;
        }

        pauseGalleryTimer();
        dragging = true;
        dragStartX = event.clientX;
        dragStartScroll = gallery.scrollLeft;
        gallery.classList.add("is-dragging");
        if (gallery.setPointerCapture) {
          gallery.setPointerCapture(event.pointerId);
        }
      });

      gallery.addEventListener("pointermove", function (event) {
        if (!dragging) {
          return;
        }

        event.preventDefault();
        gallery.scrollLeft = dragStartScroll - (event.clientX - dragStartX);
      });

      function finishDrag(event) {
        if (!dragging) {
          return;
        }

        dragging = false;
        gallery.classList.remove("is-dragging");

        var cardGap = parseFloat(window.getComputedStyle(gallery).gap) || 0;
        var advance = cards[0].getBoundingClientRect().width + cardGap;
        var nearestCard = Math.max(0, Math.min(cards.length - 1, Math.round(gallery.scrollLeft / advance)));
        gallery.scrollTo({ left: nearestCard * advance, behavior: "smooth" });
        resetGalleryTimer();
      }

      gallery.addEventListener("pointerup", finishDrag);
      gallery.addEventListener("pointercancel", finishDrag);

      var mouseDragging = false;
      var mouseStartX = 0;
      var mouseStartScroll = 0;

      gallery.addEventListener("mousedown", function (event) {
        if (event.button !== 0) {
          return;
        }

        pauseGalleryTimer();
        mouseDragging = true;
        mouseStartX = event.clientX;
        mouseStartScroll = gallery.scrollLeft;
        gallery.classList.add("is-dragging");
      });

      window.addEventListener("mousemove", function (event) {
        if (!mouseDragging) {
          return;
        }

        event.preventDefault();
        gallery.scrollLeft = mouseStartScroll - (event.clientX - mouseStartX);
      });

      window.addEventListener("mouseup", function () {
        if (!mouseDragging) {
          return;
        }

        mouseDragging = false;
        gallery.classList.remove("is-dragging");

        var cardGap = parseFloat(window.getComputedStyle(gallery).gap) || 0;
        var advance = cards[0].getBoundingClientRect().width + cardGap;
        var nearestCard = Math.max(0, Math.min(cards.length - 1, Math.round(gallery.scrollLeft / advance)));
        gallery.scrollTo({ left: nearestCard * advance, behavior: "smooth" });
        resetGalleryTimer();
      });

      document.querySelectorAll("[data-gallery-direction]").forEach(function (button) {
        function moveGallery(event) {
          if (event) {
            event.preventDefault();
            event.stopPropagation();
          }

          pauseGalleryTimer();

          var cardGap = parseFloat(window.getComputedStyle(gallery).gap) || 0;
          var advance = cards[0].getBoundingClientRect().width + cardGap;
          var currentCard = Math.max(0, Math.min(cards.length - 1, Math.round(gallery.scrollLeft / advance)));
          var direction = button.getAttribute("data-gallery-direction") === "next" ? 1 : -1;
          var targetCard = Math.max(0, Math.min(cards.length - 1, currentCard + direction));
          var targetLeft = targetCard * advance;

          if (typeof gallery.scrollTo === "function") {
            gallery.scrollTo({ left: targetLeft, behavior: "smooth" });
          } else {
            gallery.scrollLeft = targetLeft;
          }

          if (Math.abs(gallery.scrollLeft - targetLeft) > 1) {
            gallery.scrollLeft = targetLeft;
          }

          resetGalleryTimer();
        }

        button.addEventListener("pointerdown", moveGallery);
        button.addEventListener("click", function (event) {
          if (event.detail === 0) {
            moveGallery(event);
          }
        });
      });

      gallery.addEventListener("wheel", function (event) {
        event.preventDefault();
        var wheelDistance = Math.abs(event.deltaX) > Math.abs(event.deltaY) ? event.deltaX : event.deltaY;
        gallery.scrollLeft += wheelDistance;
      }, { passive: false });

      document.addEventListener("visibilitychange", function () {
        if (document.hidden) {
          window.clearInterval(galleryTimer);
        } else {
          resetGalleryTimer();
        }
      });

      resetGalleryTimer();
    }
  }
})();
