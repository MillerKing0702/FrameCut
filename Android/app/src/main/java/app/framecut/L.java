package app.framecut;
final class L {
    static volatile boolean english;
    private L(){}
    static String pick(String zh,String en){return english?en:zh;}
}
