# Workflow step order and connection rules

Q: In what order must the steps be connected?
A: Today a video run is a single line in this order: Product Input → (optional) Prompt Synthesis → Design Image → Design Approval → Apply Mockup → Mockup Approval → Generate Video → Review Video → Export ZIP. The design steps are optional, but when present they must sit between Product Input and Apply Mockup. Support for connecting steps along more than one path is planned for a future update.

Q: Why can't I connect two steps?
A: Connections must follow the run order so that neither approval step (Design Approval, Mockup Approval) can be skipped. A step can only connect to the next step in that order that is on the canvas.

Q: Why does Run say my workflow is invalid?
A: Common reasons: a required video step is missing, steps are connected out of order, Product Input has no batch or product selected, or more than eight mockups are selected.
