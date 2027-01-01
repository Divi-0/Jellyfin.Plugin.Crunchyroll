const fullStarSvg = `
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 576 512" style="width: 1.25rem"><!--!Font Awesome Free 6.6.0 by @fontawesome - https://fontawesome.com License - https://fontawesome.com/license/free Copyright 2024 Fonticons, Inc.--><path fill="#fff" d="M316.9 18C311.6 7 300.4 0 288.1 0s-23.4 7-28.8 18L195 150.3 51.4 171.5c-12 1.8-22 10.2-25.7 21.7s-.7 24.2 7.9 32.7L137.8 329 113.2 474.7c-2 12 3 24.2 12.9 31.3s23 8 33.8 2.3l128.3-68.5 128.3 68.5c10.8 5.7 23.9 4.9 33.8-2.3s14.9-19.3 12.9-31.3L438.5 329 542.7 225.9c8.6-8.5 11.7-21.2 7.9-32.7s-13.7-19.9-25.7-21.7L381.2 150.3 316.9 18z"/></svg>
`;

const emptyStarSvg = `
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 576 512" style="width: 1.25rem"><!--!Font Awesome Free 6.6.0 by @fontawesome - https://fontawesome.com License - https://fontawesome.com/license/free Copyright 2024 Fonticons, Inc.--><path fill="#fff" d="M287.9 0c9.2 0 17.6 5.2 21.6 13.5l68.6 141.3 153.2 22.6c9 1.3 16.5 7.6 19.3 16.3s.5 18.1-5.9 24.5L433.6 328.4l26.2 155.6c1.5 9-2.2 18.1-9.7 23.5s-17.3 6-25.3 1.7l-137-73.2L151 509.1c-8.1 4.3-17.9 3.7-25.3-1.7s-11.2-14.5-9.7-23.5l26.2-155.6L31.1 218.2c-6.5-6.4-8.7-15.9-5.9-24.5s10.3-14.9 19.3-16.3l153.2-22.6L266.3 13.5C270.4 5.2 278.7 0 287.9 0zm0 79L235.4 187.2c-3.5 7.1-10.2 12.1-18.1 13.3L99 217.9 184.9 303c5.5 5.5 8.1 13.3 6.8 21L171.4 443.7l105.2-56.2c7.1-3.8 15.6-3.8 22.6 0l105.2 56.2L384.2 324.1c-1.3-7.7 1.2-15.5 6.8-21l85.9-85.1L358.6 200.5c-7.8-1.2-14.6-6.1-18.1-13.3L287.9 79z"/></svg>
`;

const thumbsUpSvg = `
<svg fill="#dadada" style="height: 1.25rem; width: 1.25rem; margin-right: .25rem;" xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" data-t="thumbs-up-svg" aria-labelledby="thumbs-up-svg" aria-hidden="true" role="img"><path d="M7 20h12v-4c0-.155.036-.309.105-.447l1.33-2.658c.28-.561.28-1.229 0-1.79L19.382 9H14a1 1 0 0 1-1-1V4c0-1.103-.897-2-2-2h-1v4.879a3.973 3.973 0 0 1-1.172 2.828l-.021.021L7 11.432V20zm12 2H6a1 1 0 0 1-1-1V11a1 1 0 0 1 .314-.728l2.109-1.989C7.795 7.906 8 7.408 8 6.879V1a1 1 0 0 1 1-1h2c2.206 0 4 1.794 4 4v3h4.382c.764 0 1.449.424 1.789 1.106l1.053 2.105a4.02 4.02 0 0 1 0 3.578L21 16.236V20c0 1.103-.897 2-2 2zm-17-.063a1 1 0 0 1-1-1V11a1 1 0 0 1 2 0v9.938a1 1 0 0 1-1 1z"></path></svg>
`;

//this file is not transpiled and also runs in the browsers of older TVs (e.g. webOS 4 = Chrome 53). Newer syntax like
//async functions or "??" prevents the whole script from loading there

const observeUrlChange = () => {
    let oldHref = document.location.href;
    const body = document.querySelector("body");
    const bodyObserver = new MutationObserver(_ => {
        const header = document.querySelector("div.skinHeader");
        
        if(header === null){
            return;
        }
        
        const observer = new MutationObserver(_ => {
            if (oldHref !== document.location.href) {
                oldHref = document.location.href;
                featureSelect()
            }
        });
        observer.observe(header, { childList: true, subtree: true, attributes: true });
        bodyObserver.disconnect()
    });
    bodyObserver.observe(body, { childList: true, subtree: true, attributes: true });
};

window.onload = observeUrlChange;

function featureSelect(){
    if(document.location.href.includes("details")){
        const urlParams = new URLSearchParams(document.location.hash.split("?")[1]);
        const id = urlParams.get('id');

        const body = document.querySelector("body");
        const bodyObserver = new MutationObserver(_ => {
            let itemSetWatchedButton = document.querySelector(`div.itemDetailPage:not(.hide) button[is=emby-playstatebutton][data-id="${id}"]`);
            
            if(itemSetWatchedButton === null){
                return
            }
            
            if((itemSetWatchedButton.hasAttribute("data-itemtype") && itemSetWatchedButton.attributes["data-itemtype"].value === "Series") ||
                (itemSetWatchedButton.hasAttribute("data-type") && itemSetWatchedButton.attributes["data-type"].value === "Series")){
                _ = showReviews(id)
            }
            else if((itemSetWatchedButton.hasAttribute("data-itemtype") && itemSetWatchedButton.attributes["data-itemtype"].value === "Episode") ||
                (itemSetWatchedButton.hasAttribute("data-type") && itemSetWatchedButton.attributes["data-type"].value === "Episode")){
                _ = showComments(id)
            }
            else if((itemSetWatchedButton.hasAttribute("data-itemtype") && itemSetWatchedButton.attributes["data-itemtype"].value === "Movie") ||
                (itemSetWatchedButton.hasAttribute("data-type") && itemSetWatchedButton.attributes["data-type"].value === "Movie")){
                _ = showReviews(id)
                _ = showComments(id)
            }
            
            bodyObserver.disconnect();
        });

        bodyObserver.observe(body, { childList: true, subtree: true, attributes: true });
    }
}

function showReviews(id) {
    let element = document.querySelector("div.itemDetailPage:not(.hide) div.detailPageWrapperContainer")

    if(element.querySelector('div#crunchyroll-reviews-wrapper') !== null){
        return;
    }
    
    fetchFromPlugin(`reviews/${id}`).then(json => {
        if(json === null){
            //don't show review html, on items where no reviews could be found
            return;
        }

        element.appendChild(getReviewsHtml(json.Reviews));
        makeReachableWithRemote(element.querySelector("#crunchyroll-reviews"));
    });
}

function showComments(id) {
    let element = document.querySelector("div.itemDetailPage:not(.hide) div.detailPageWrapperContainer")

    if(element.querySelector('div#crunchyroll-comments') !== null){
        return;
    }
    
    fetchComments(id).then(comments => {
        if(comments === null){
            //don't show comments html, on items where no comments could be found
            return;
        }

        element.appendChild(getCommentsHtml(comments));
        makeReachableWithRemote(element.querySelector("#crunchyroll-comments"));
    });
}

//returns null, when nothing is stored for the item; an empty array, when the item was searched but has no comments
function fetchComments(id) {
    return fetchFromPlugin(`comments/${id}?pageNumber=1&pageSize=50`)
        .then(json => json === null ? null : json.Comments);
}

function fetchFromPlugin(path) {
    return fetch(`${window.location.origin}/api/crunchyrollPlugin/crunchyroll/${path}`)
        .then(response => {
            if(response.status === 404){
                return null;
            }
            if (!response.ok) {
                throw new Error(`fetch ${path} failed`);
            }

            return response.json();
        })
        .catch(error => {
            console.error(error.message);
            return null;
        });
}

const isTvLayout = () => document.documentElement.classList.contains("layout-tv");

//the page is only a flex container in the desktop layout, so "align-self" does not center on TVs and phones
function centerOnDetailPage(element) {
    element.classList.add("padded-left", "padded-right"); //the side padding of the other sections
    element.style.boxSizing = "border-box";
    element.style.width = "fit-content";
    element.style.maxWidth = "100%";
    element.style.marginLeft = "auto";
    element.style.marginRight = "auto";
}

//a remote control can only scroll to elements that can have the focus. Jellyfin scrolls the focused element to the
//center, so a text that is higher than the screen needs several of them, otherwise only its middle can be read
function makeReachableWithRemote(container) {
    if(!isTvLayout()){
        return;
    }

    const makeFocusable = element => {
        element.classList.add("focusable");
        element.tabIndex = 0;
    };

    Array.from(container.children).forEach(element => {
        const stopCount = Math.ceil(element.offsetHeight / (window.innerHeight * .6));
        if(stopCount <= 1){
            makeFocusable(element);
            return;
        }

        element.style.position = "relative";
        for (let i = 0; i < stopCount; i++){
            const stop = document.createElement("div");
            stop.style.position = "absolute";
            stop.style.left = "0";
            stop.style.right = "0";
            stop.style.top = `${100 / stopCount * i}%`;
            stop.style.height = `${100 / stopCount}%`;
            stop.style.pointerEvents = "none";
            makeFocusable(stop);
            element.appendChild(stop);
        }
    });
}

function getReviewsHtml(reviews){
    let reviewsWrapper = document.createElement("div");
    reviewsWrapper.id = "crunchyroll-reviews-wrapper"
    centerOnDetailPage(reviewsWrapper);

    reviewsWrapper.innerHTML = `
    <h5 style="font-size: 1.25rem; line-height: 1.625rem; font-weight: 600;">${reviews.length} Reviews</h5>
    `
    
    let reviewsElement = document.createElement("div");
    reviewsElement.id = "crunchyroll-reviews"
    reviewsElement.style.display = "flex";
    reviewsElement.style.flexDirection = "column";
    reviewsElement.style.maxWidth = "54.375rem";

    reviewsWrapper.appendChild(reviewsElement);

    reviews.forEach(review => {
        let root = document.createElement("div")
        
        let starBody = "";
        for (let i = 0; i < review.AuthorRating; i++){
            starBody += fullStarSvg;
        }
        
        const maxRating = 5;
        for (let i = 0; i < maxRating - review.AuthorRating; i++){
            starBody += emptyStarSvg;
        }
        
        root.innerHTML = reviewHtml
            .replace("{AvatarUri}", review.Author.AvatarUri)
            .replace("{Username}", review.Author.Username)
            .replace("{Title}", review.Title)
            .replace("{Body}", review.Body)
            .replace("{Stars}", starBody)
            .replace("{Rating}", review.Rating);


        root.style.marginBottom = "2rem"; //no row-gap, TVs before webOS 22 do not support it with flex
        reviewsElement.appendChild(root);
    })
    
    return reviewsWrapper;
}

function getCommentsHtml(comments){
    let commentsWrapper = document.createElement("div");
    commentsWrapper.id = "crunchyroll-comments-wrapper"
    commentsWrapper.style.marginBottom = ".5rem";
    centerOnDetailPage(commentsWrapper);
    
    commentsWrapper.innerHTML = `
    <h5 style="font-size: 1.25rem; line-height: 1.625rem; font-weight: 600;">${comments.length} Comments</h5>
    `
    
    let commentsElement = document.createElement("div");
    commentsElement.id = "crunchyroll-comments"
    commentsElement.style.display = "flex";
    commentsElement.style.flexDirection = "column";
    commentsElement.style.maxWidth = "54.375rem";

    commentsWrapper.appendChild(commentsElement);

    comments.forEach(comment => {
        let root = document.createElement("div")
        root.innerHTML = commentHtml
            .replace("{AvatarUri}", comment.AvatarIconUri)
            .replace("{Username}", comment.Author)
            .replace("{Message}", comment.Message)
            .replace("{Likes}", comment.Likes);


        root.style.marginBottom = "2.2rem";
        commentsElement.appendChild(root);
    })
    
    return commentsWrapper;
}

const reviewHtml = `
<div class="crunchyroll-review" style="display: grid; grid-template: 'avatar-section details-section' auto 'avatar-section footer-section' auto / 3.75rem; row-gap: 0.7rem; column-gap: 1.875rem;">
    <div>
      <img src="{AvatarUri}" alt="Avatar" width="62px" height="62px" style="border-radius: 50%">
    </div>
    <div style="display: flex; flex-direction: column;">
      <h5 style="display: inline-block; overflow-wrap: break-word; word-break: break-word; line-height: 1.5rem; 
      font-size: 1rem; font-weight: 600; font-family: Lato, Helvetica Neue, helvetica, sans-serif; margin: 0 0 1rem 0;
       color: #fff;">
      {Username}</h5>
      <div class="stars" style="display: flex; flex-direction: row; margin-bottom: 0.75rem; column-gap: 0.1rem">
          {Stars}
      </div>
      <div style="display: grid; grid-row-gap: 0.75rem">
          <h3 style="font-family: Lato,Helvetica Neue,helvetica,sans-serif;line-height: 1.625rem;font-size: 1.25rem;font-weight: 600; 
          margin: 0; color: #fff;">{Title}</h3>
          <p style="font-size: 1rem;font-family: Lato, Helvetica Neue, helvetica, sans-serif;;font-weight: 500;line-height: 1.5rem; 
          margin: 0;  color: #fff;">{Body}</p>
      </div>
    </div>
  <div></div>
  <div class="rating-section" style="height: 24px">
    <span style="font-size: 0.875rem; color: #a0a0a0;">{Rating}</span>
  </div>
</div>
`;
const commentHtml = `
<div class="crunchyroll-comment" style="display: grid; grid-template-columns: 62px 1fr; gap: 1.875rem;">
      <img src="{AvatarUri}" alt="Avatar" width="62px" height="62px" style="border-radius: 50%">
    <div>
      <div style="margin-bottom: .25rem;">
          <h5 style="display: inline-block; overflow-wrap: break-word; word-break: break-word; line-height: 1.5rem; 
          font-size: 1rem; font-weight: 600; font-family: Lato, Helvetica Neue, helvetica, sans-serif; margin: 0;
           color: #fff;">
          {Username}</h5>
      </div>
      <div style="margin-bottom: .5rem;">
          <p style="font-size: 1rem;font-family: Lato, Helvetica Neue, helvetica, sans-serif;;font-weight: 500;line-height: 1.5rem; 
          margin: 0;  color: #fff;">{Message}</p>
      </div>
      <div class="likes" style="height: 20px; display: flex; align-items: center; font-size: .75rem; line-height: 1rem;">
        ${thumbsUpSvg}
        {Likes}
      </div>
    </div>
</div>
`;

//comments inside the video player

const playerCommentsCss = `
.crunchyrollPlayerComments {
    position: fixed;
    top: 5em;
    right: 1em;
    bottom: 10em;
    z-index: 2; /* above the player header, it has 1 */
    width: 26em;
    display: flex;
    flex-direction: column;
    overflow: hidden;
    border-radius: .75em;
    background: rgba(24, 24, 24, .94);
    color: #fff;
    user-select: text;
    animation: crunchyrollPlayerCommentsOpen .2s ease-out;
}

.crunchyrollPlayerComments-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: .5em .5em .5em 1em;
    border-bottom: 1px solid rgba(255, 255, 255, .15);
}

.crunchyrollPlayerComments-title {
    margin: 0;
    font-size: 1.15em;
    font-weight: 600;
}

.crunchyrollPlayerComments-count {
    margin-left: .4em;
    font-weight: 400;
    color: #a0a0a0;
}

.crunchyrollPlayerComments-list {
    flex: 1;
    min-height: 0;
    overflow-y: auto;
    overscroll-behavior: contain;
    padding: 1em;
    scrollbar-width: thin;
    scrollbar-color: rgba(255, 255, 255, .3) transparent;
    outline-offset: -2px; /* the panel would cut off the focus ring */
}

.crunchyrollPlayerComments-item {
    display: flex;
}

.crunchyrollPlayerComments-item + .crunchyrollPlayerComments-item {
    margin-top: 1.25em;
}

.crunchyrollPlayerComments-avatar {
    flex: none;
    margin-right: .75em;
    width: 2.5em;
    height: 2.5em;
    overflow: hidden;
    border-radius: 50%;
    background: #3a3a3a;
}

.crunchyrollPlayerComments-avatar img {
    display: block;
    width: 100%;
    height: 100%;
    object-fit: cover;
}

.crunchyrollPlayerComments-content {
    flex: 1;
    min-width: 0;
    line-height: 1.4;
    overflow-wrap: break-word;
}

.crunchyrollPlayerComments-author {
    font-size: .9em;
    font-weight: 600;
    color: #c8c8c8;
}

.crunchyrollPlayerComments-message {
    margin: .15em 0 .35em;
    white-space: pre-line;
}

.crunchyrollPlayerComments-timestamp {
    margin: 0;
    padding: 0;
    border: 0;
    background: none;
    color: #00a4dc;
    font: inherit;
    text-decoration: underline;
    cursor: pointer;
}

/* not part of the video, looks like normal text */
.crunchyrollPlayerComments-timestamp:disabled {
    color: inherit;
    text-decoration: none;
    cursor: inherit;
}

.layout-tv .crunchyrollPlayerComments-timestamp:focus {
    outline: none;
    border-radius: .1em;
    background: #00a4dc;
    box-shadow: 0 0 0 .2em #00a4dc;
    color: #fff;
    text-decoration: none;
}

.crunchyrollPlayerComments-likes {
    display: flex;
    align-items: center;
    font-size: .8em;
    color: #dadada;
}

/* keep the "skip intro" button reachable next to the comments */
.crunchyrollPlayerComments-open .skip-button {
    margin-right: 29em;
}

/* the "next up" dialog is always above the comments, its own background is too transparent for that */
.crunchyrollPlayerComments-open .upNextContainer {
    z-index: 3;
    background-color: #101010;
}

/* jellyfin sometimes only makes the closed dialog transparent, it must not block the comments then */
.crunchyrollPlayerComments-open .upNextDialog-hidden {
    pointer-events: none;
}

/* small screens: sheet at the bottom, like on a phone in the youtube app */
@media all and (max-width: 50em) and (orientation: portrait) {
    .crunchyrollPlayerComments {
        top: auto;
        right: 0;
        bottom: 0;
        left: 0;
        width: auto;
        height: 60%;
        border-radius: .75em .75em 0 0;
    }

    .crunchyrollPlayerComments-open .skip-button {
        margin-right: 1em;
    }

    .crunchyrollPlayerComments-open .skip-button-container {
        bottom: calc(60% + 1em);
    }
}

/* phone in landscape: not enough height to keep the player controls free */
@media all and (max-height: 32em) and (orientation: landscape) {
    .crunchyrollPlayerComments {
        top: 0;
        right: 0;
        bottom: 0;
        width: 45%;
        border-radius: 0;
    }
}

@keyframes crunchyrollPlayerCommentsOpen {
    from {
        opacity: 0;
        transform: translateX(1.5em);
    }
}

@media (prefers-reduced-motion: reduce) {
    .crunchyrollPlayerComments {
        animation: none;
    }
}
`;

const playerCommentsPanelHtml = `
<div class="crunchyrollPlayerComments hide" role="dialog" aria-label="Comments">
    <div class="crunchyrollPlayerComments-header">
        <h3 class="crunchyrollPlayerComments-title">Comments<span class="crunchyrollPlayerComments-count"></span></h3>
        <button is="paper-icon-button-light" type="button" class="crunchyrollPlayerComments-close autoSize" title="Close" aria-label="Close">
            <span class="material-icons close" aria-hidden="true"></span>
        </button>
    </div>
    <div class="crunchyrollPlayerComments-list focusable" tabindex="0"></div>
</div>
`;

const playerCommentsButtonHtml = `
<button is="paper-icon-button-light" type="button" class="btnCrunchyrollComments hide autoSize" aria-expanded="false">
    <span class="xlargePaperIconButton material-icons comment" aria-hidden="true"></span>
</button>
`;

//by key code, because gamepads and some TVs do not send a key name. The codes are the same as in jellyfin
const playerCommentsKeyCodes = {
    up: [38, 138, 203, 211],
    down: [40, 139, 204, 212],
    left: [37, 140, 205, 214],
    right: [39, 141, 206, 213],
    page: [33, 34, 35, 36], //page up, page down, end, home
    back: [27 /* Escape */, 196 /* gamepad B */, 461 /* webOS */, 10009 /* Tizen */],
    backspace: 8, //back on Hisense TVs
    enter: 13
};

function initPlayerComments() {
    const style = document.createElement("style");
    style.textContent = playerCommentsCss;
    document.head.appendChild(style);

    document.addEventListener("viewshow", event => {
        //jellyfin caches views, a cached player already has the button
        if (event.target.id === "videoOsdPage" && event.target.querySelector(".btnCrunchyrollComments") === null) {
            addCommentsToPlayer(event.target);
        }
    });
}

function addCommentsToPlayer(view) {
    const favoriteButton = view.querySelector(".btnUserRating");
    if (favoriteButton === null) {
        return;
    }

    favoriteButton.insertAdjacentHTML("beforebegin", playerCommentsButtonHtml);
    view.insertAdjacentHTML("beforeend", playerCommentsPanelHtml);

    const button = view.querySelector(".btnCrunchyrollComments");
    const panel = view.querySelector(".crunchyrollPlayerComments");
    const list = panel.querySelector(".crunchyrollPlayerComments-list");
    const closeButton = panel.querySelector(".crunchyrollPlayerComments-close");
    let currentItemId = null;
    let storedDurations = [];

    const isOpen = () => !panel.classList.contains("hide");

    //e.g. "20:15" can also be the time of day, seeking behind the end would start the next episode
    const updateTimestamps = () => {
        const duration = getPlayerDuration(storedDurations);
        list.querySelectorAll(".crunchyrollPlayerComments-timestamp").forEach(timestamp => {
            timestamp.disabled = Number(timestamp.dataset.seconds) >= duration;
        });
    };

    const setOpen = open => {
        panel.classList.toggle("hide", !open);
        document.body.classList.toggle("crunchyrollPlayerComments-open", open);
        button.setAttribute("aria-expanded", open);

        if (open) {
            document.addEventListener("keydown", closeOnBackKey, true);
            updateTimestamps();
            list.focus();
        } else {
            document.removeEventListener("keydown", closeOnBackKey, true);
        }
    };

    const closeOnBackKey = event => {
        const isBackKey = playerCommentsKeyCodes.back.includes(event.keyCode)
            || (isTvLayout() && event.keyCode === playerCommentsKeyCodes.backspace);
        if (!isBackKey || document.querySelector(".dialogContainer .dialog.opened") !== null) {
            return;
        }

        //without this, the player handles the key too and hides its controls or stops the playback
        event.preventDefault();
        event.stopPropagation();
        setOpen(false);
        button.focus();
    };

    const showCommentsOfItem = itemId => {
        if (itemId === currentItemId) {
            return;
        }

        currentItemId = itemId;
        storedDurations = [];
        (itemId === null ? Promise.resolve(null) : fetchComments(itemId)).then(comments => {
            //otherwise the next episode was started while loading
            if (itemId !== currentItemId) {
                return;
            }

            renderComments(comments);
            if (comments !== null && comments.length > 0) {
                fetchStoredDurations(itemId).then(durations => {
                    if (itemId === currentItemId) {
                        storedDurations = durations;
                        updateTimestamps();
                    }
                });
            }
        });
    };

    const renderComments = comments => {
        const hadFocus = list.contains(document.activeElement);
        const count = comments === null ? 0 : comments.length;
        button.classList.toggle("hide", comments === null);
        button.disabled = count === 0;
        button.title = count === 0 ? "No comments" : `Comments (${count})`;
        button.setAttribute("aria-label", button.title);

        panel.querySelector(".crunchyrollPlayerComments-count").textContent = count;
        list.textContent = "";
        if (comments !== null) {
            comments.forEach(comment => list.appendChild(getPlayerCommentElement(comment)));
        }
        list.scrollTop = 0;
        updateTimestamps();

        if (count === 0 && isOpen()) {
            setOpen(false);
        } else if (hadFocus) {
            //the focused timestamp was removed, without focus a remote control would leave the comments
            list.focus();
        }
    };

    //the player sets the id of the playing item on the favorite button, also when the next episode starts
    new MutationObserver(() => showCommentsOfItem(favoriteButton.getAttribute("data-id")))
        .observe(favoriteButton, { attributes: true, attributeFilter: ["data-id"] });

    //on TVs the "next up" dialog takes the focus and it is lost, when the dialog is hidden
    const upNext = view.querySelector(".upNextContainer");
    new MutationObserver(() => {
        const isHidden = upNext.classList.contains("hide") || upNext.classList.contains("upNextDialog-hidden");
        const isFocusLost = document.activeElement === document.body || upNext.contains(document.activeElement);
        if (isTvLayout() && isOpen() && isHidden && isFocusLost) {
            list.focus();
        }
    }).observe(upNext, { attributes: true, attributeFilter: ["class"] });

    view.addEventListener("viewbeforehide", () => {
        setOpen(false);
        button.classList.add("hide");
        currentItemId = null;
    });

    button.addEventListener("click", () => setOpen(!isOpen()));
    closeButton.addEventListener("click", () => {
        setOpen(false);
        button.focus();
    });

    list.addEventListener("click", event => {
        const timestamp = event.target.closest(".crunchyrollPlayerComments-timestamp");
        if (timestamp !== null) {
            seekPlayer(view, Number(timestamp.dataset.seconds), getPlayerDuration(storedDurations));
        }
    });

    //the player toggles pause on pointerdown/click and changes the volume on wheel
    ["pointerdown", "click", "wheel"].forEach(type =>
        panel.addEventListener(type, event => event.stopPropagation()));

    panel.addEventListener("keydown", event => {
        const { up, down, left, right, page, enter } = playerCommentsKeyCodes;
        const isVertical = up.concat(down).includes(event.keyCode);

        if (isTvLayout() && (isVertical || left.concat(right).includes(event.keyCode))) {
            //the player would seek or move the focus out of the comments
            event.preventDefault();
            event.stopPropagation();
            navigateWithRemote(down.concat(right).includes(event.keyCode), isVertical);
        } else if (isTvLayout() && event.keyCode === enter && event.target === list) {
            //the player would toggle pause and take the focus
            event.stopPropagation();
        } else if (list.contains(event.target) && (isVertical || page.includes(event.keyCode))) {
            //the browser scrolls the comments, the player would change the volume, seek or switch the chapter
            event.stopPropagation();
        }
    });

    //moves from timestamp to timestamp, the comments are scrolled when the next timestamp is not visible
    const navigateWithRemote = (isForward, isVertical) => {
        const focused = document.activeElement;
        if (focused === closeButton) {
            if (isForward && isVertical) {
                list.focus();
            }
            return;
        }

        const listRect = list.getBoundingClientRect();
        const isVisible = element => {
            const rect = element.getBoundingClientRect();
            return rect.top >= listRect.top && rect.bottom <= listRect.bottom;
        };

        const timestamps = Array.from(list.querySelectorAll(".crunchyrollPlayerComments-timestamp:not(:disabled)"));
        if (!isForward) {
            timestamps.reverse();
        }

        const focusedIndex = timestamps.indexOf(focused);
        const next = focusedIndex === -1 ? timestamps.find(isVisible) : timestamps[focusedIndex + 1];

        if (next !== undefined && isVisible(next)) {
            next.focus();
        } else if (isVertical && !isForward && list.scrollTop === 0) {
            closeButton.focus();
        } else if (isVertical) {
            list.scrollTop += list.clientHeight * (isForward ? .4 : -.4);
            if (focusedIndex !== -1 && !isVisible(focused)) {
                list.focus();
            }
        }
    };
}

//in seconds, one for each version of the video
function fetchStoredDurations(itemId) {
    return Promise.resolve()
        .then(() => ApiClient.getItem(ApiClient.getCurrentUserId(), itemId))
        .then(item => item.MediaSources.map(source => source.RunTimeTicks / 10000000).filter(duration => duration > 0))
        .catch(error => {
            console.error(error);
            return [];
        });
}

//jellyfin seeks with the stored duration, the one of the browser can be different. It is only used to find the version
//that is playing and when nothing is stored. NaN, when both are unknown
function getPlayerDuration(storedDurations) {
    const video = document.querySelector("video.htmlvideoplayer");
    const browserDuration = video === null ? NaN : video.duration;
    if (storedDurations.length === 0) {
        return browserDuration;
    }

    const getDifference = duration => Math.abs(duration - browserDuration);
    return storedDurations.reduce((closest, duration) =>
        getDifference(duration) < getDifference(closest) ? duration : closest);
}

function seekPlayer(view, seconds, duration) {
    const slider = view.querySelector(".osdPositionSlider");
    if (slider.disabled || !isFinite(duration) || seconds >= duration) {
        return;
    }

    //seeking with the slider of the player instead of video.currentTime, so transcoded streams and SyncPlay work too
    const step = slider.step;
    slider.step = "any"; //otherwise the position is rounded
    //jellyfin rounds the position down, without the tenth of a second 0:20 can become 19.999 and is shown as 0:19
    slider.value = (seconds + .1) / duration * 100;
    slider.dispatchEvent(new Event("change", { bubbles: true }));
    slider.step = step;
}

function getPlayerCommentElement(comment) {
    const root = document.createElement("div");
    root.className = "crunchyrollPlayerComments-item";
    root.innerHTML = `
    <div class="crunchyrollPlayerComments-avatar"></div>
    <div class="crunchyrollPlayerComments-content">
        <div class="crunchyrollPlayerComments-author"></div>
        <p class="crunchyrollPlayerComments-message"></p>
        <div class="crunchyrollPlayerComments-likes">${thumbsUpSvg}<span></span></div>
    </div>
    `;

    root.querySelector(".crunchyrollPlayerComments-author").textContent = decodeHtmlEntities(comment.Author);
    appendTextWithTimestamps(root.querySelector(".crunchyrollPlayerComments-message"), decodeHtmlEntities(comment.Message));
    root.querySelector(".crunchyrollPlayerComments-likes span").textContent = comment.Likes;

    if (comment.AvatarIconUri) {
        const avatar = document.createElement("img");
        avatar.alt = "";
        avatar.loading = "lazy";
        avatar.addEventListener("error", () => avatar.remove());
        avatar.src = comment.AvatarIconUri;
        root.querySelector(".crunchyrollPlayerComments-avatar").appendChild(avatar);
    }

    return root;
}

//timestamps like "0:20", "00:20" or "1:02:33" are added as links
function appendTextWithTimestamps(element, text) {
    const timestampRegex = /\b(?:(\d{1,2}):)?(\d{1,3}):([0-5]\d)\b/g;
    let textStart = 0;
    let match;

    while ((match = timestampRegex.exec(text)) !== null) {
        const timestamp = document.createElement("button");
        timestamp.type = "button";
        timestamp.className = "crunchyrollPlayerComments-timestamp";
        timestamp.textContent = match[0];
        timestamp.dataset.seconds = Number(match[1] || 0) * 3600 + Number(match[2]) * 60 + Number(match[3]);

        element.appendChild(document.createTextNode(text.slice(textStart, match.index)));
        element.appendChild(timestamp);
        textStart = match.index + match[0].length;
    }

    element.appendChild(document.createTextNode(text.slice(textStart)));
}

//the texts are stored like in the archived html, e.g. "&#x27;" instead of "'". A textarea only decodes the entities
//and never creates elements, so a comment can not inject html
function decodeHtmlEntities(text) {
    const textarea = document.createElement("textarea");
    textarea.innerHTML = text;
    return textarea.value;
}

initPlayerComments();
