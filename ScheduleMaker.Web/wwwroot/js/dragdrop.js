// Makes the schedule board's post-its actually draggable. Two things HTML5 drag-and-drop needs that
// Blazor cannot do for us:
//
//  1. dragover/dragenter must be preventDefault()-ed over a drop target, or the browser decides the
//     element is not a drop target and never fires `drop` at all. Blazor's
//     `@ondragover:preventDefault` is NOT enough on its own: it only records a flag on the element
//     (EventDelegator.setPreventDefault), and the document-level listener that reads that flag is
//     registered only for events that have a real `@on…` handler. With no @ondragover handler the
//     flag is never read — and adding one would send a SignalR round trip on every pointer move of
//     every drag.
//  2. dataTransfer.setData(), which Firefox requires before it will start a drag at all. Blazor's
//     DragEventArgs carries a serialized *copy*, so no server-side handler can touch the real
//     dataTransfer.
//
// Nothing about the board's rules lives here. @ondragstart / @ondrop / @ondragend still run on the
// server, and ScheduleStateService remains the single authority on what may be placed where.
(function () {
    'use strict';

    // Both palette tiles and lessons already on the board; disabled tiles render draggable="false".
    var TILE = '.postit[draggable="true"]';
    var CELL = '.drop-cell';

    function closest(target, selector) {
        return target instanceof Element ? target.closest(selector) : null;
    }

    document.addEventListener('dragstart', function (e) {
        if (!closest(e.target, TILE) || !e.dataTransfer) {
            return;
        }

        // The payload is never read — the server already knows what is being dragged from
        // @ondragstart. Firefox just refuses to start a drag without one.
        e.dataTransfer.setData('text/plain', 'schedulemaker');
        e.dataTransfer.effectAllowed = 'move';
    });

    function allowDrop(e) {
        if (!closest(e.target, CELL)) {
            return;
        }

        // "Yes, you may drop here" — without this the drop never happens.
        e.preventDefault();
        if (e.dataTransfer) {
            e.dataTransfer.dropEffect = 'move';
        }
    }

    document.addEventListener('dragenter', allowDrop);
    document.addEventListener('dragover', allowDrop);

    // Stops the browser doing anything of its own with the dropped payload; Blazor's @ondrop still
    // runs, since preventDefault doesn't stop propagation.
    document.addEventListener('drop', function (e) {
        if (closest(e.target, CELL)) {
            e.preventDefault();
        }
    });
})();
